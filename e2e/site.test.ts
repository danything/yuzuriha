/**
 * 配信の振る舞い (ページ・map.json・assets/ の版とキャッシュ・圧縮・404)。
 * Bun 版の server.ts と .NET 版の両方に同じものを流す (e2e/server.ts)。
 */
import { afterAll, beforeAll, describe, expect, test } from "bun:test";

import { type Server, start, writeMap } from "./server.ts";

const IMMUTABLE = "public, max-age=31536000, immutable";
const REVALIDATE = "public, max-age=0, must-revalidate";
/** /healthz は .NET 版から (Bun 版には無い) */
const legacy = process.env.YUZURIHA_LEGACY === "1";

let server: Server;
const get = (path: string, headers: Record<string, string> = {}) =>
  // 試験は自分で圧縮を選ぶので、fetch に勝手に Accept-Encoding を付けさせず、展開もさせない
  fetch(`${server.url}${path}`, {
    headers: { "accept-encoding": "identity", ...headers },
    decompress: false,
  } as RequestInit);

beforeAll(async () => {
  server = await start();
});
afterAll(() => server?.stop());

/** ページが読む assets/ の URL と、そこに付いた版 */
async function stampedAssets(): Promise<Map<string, string>> {
  const html = await (await get("/")).text();
  return new Map(
    [...html.matchAll(/["']\.\/assets\/([^"'?]+)\?v=([^"']+)["']/g)].map(
      (m) => [m[1], m[2]],
    ),
  );
}

describe("ページ", () => {
  test("/ と /index.html は同じページ", async () => {
    const root = await get("/");
    const index = await get("/index.html");
    expect(root.status).toBe(200);
    expect(root.headers.get("content-type")).toBe("text/html;charset=utf-8");
    expect(root.headers.get("cache-control")).toBe(REVALIDATE);
    expect(root.headers.get("x-robots-tag")).toBe("noindex, nofollow");
    expect(root.headers.get("etag")).toMatch(/^W\/"[\w-]{16}"$/);
    expect(index.headers.get("etag")).toBe(root.headers.get("etag"));
    expect(await index.text()).toBe(await root.text());
  });

  test("ページが読む assets/ にはどれも今の中身の版が付く", async () => {
    const stamped = await stampedAssets();
    expect(stamped.has("main.js")).toBe(true);
    expect(stamped.has("maplibre-gl.mjs")).toBe(true);
    expect(stamped.has("styles.css")).toBe(true);
    for (const [name, version] of stamped) {
      const res = await get(`/assets/${name}?v=${version}`);
      expect(res.status).toBe(200);
      expect(res.headers.get("etag")).toBe(`W/"${version}"`);
      expect(res.headers.get("cache-control")).toBe(IMMUTABLE);
    }
    const html = await (await get("/")).text();
    // 版の無いまま残る ./assets/ の URL が無い
    expect(html).not.toMatch(/["']\.\/assets\/[^"'?]+["']/);
  });

  test("同じ版を持っていれば 304", async () => {
    const first = await get("/");
    const etag = first.headers.get("etag") ?? "";
    const again = await get("/", { "if-none-match": etag });
    expect(again.status).toBe(304);
    expect(again.headers.get("etag")).toBe(etag);
    expect(again.headers.get("cache-control")).toBe(REVALIDATE);
    expect(again.headers.get("x-robots-tag")).toBe("noindex, nofollow");
    expect(await again.text()).toBe("");
  });
});

describe("assets/", () => {
  test("版の無い URL と古い版の URL は毎回問い合わせさせる", async () => {
    const plain = await get("/assets/main.js");
    expect(plain.status).toBe(200);
    expect(plain.headers.get("cache-control")).toBe(REVALIDATE);
    expect(plain.headers.get("content-type")).toBe(
      "text/javascript;charset=utf-8",
    );
    const old = await get("/assets/main.js?v=old");
    expect(old.headers.get("cache-control")).toBe(REVALIDATE);
  });

  test("下のフォルダ (地理院の注記とスプライト) も配る", async () => {
    const anno = await get("/assets/gsi/anno.json");
    expect(anno.status).toBe(200);
    expect(anno.headers.get("content-type")).toBe(
      "application/json;charset=utf-8",
    );
    const sprite = await get("/assets/gsi/sprite/std.png");
    expect(sprite.headers.get("content-type")).toBe("image/png");
  });

  test("拡張子ごとの種類", async () => {
    for (const [path, type] of [
      ["/assets/styles.css", "text/css;charset=utf-8"],
      ["/assets/maplibre-gl.mjs", "text/javascript;charset=utf-8"],
      ["/assets/favicon.svg", "image/svg+xml"],
      ["/assets/apple-touch-icon.png", "image/png"],
    ]) {
      expect((await get(path)).headers.get("content-type")).toBe(type);
    }
  });
});

describe("圧縮", () => {
  test("zstd を受けるなら zstd、gzip だけなら gzip、どちらも無ければそのまま", async () => {
    const plain = new Uint8Array(
      await (await get("/assets/main.js")).arrayBuffer(),
    );

    const zstd = await get("/assets/main.js", {
      "accept-encoding": "gzip, zstd",
    });
    expect(zstd.headers.get("content-encoding")).toBe("zstd");
    expect(zstd.headers.get("vary")?.toLowerCase()).toBe("accept-encoding");
    expect(zstd.headers.get("content-type")).toBe(
      "text/javascript;charset=utf-8",
    );
    const unzstd = Bun.zstdDecompressSync(
      new Uint8Array(await zstd.arrayBuffer()),
    );
    expect(new Uint8Array(unzstd)).toEqual(plain);

    const gzip = await get("/assets/main.js", { "accept-encoding": "gzip" });
    expect(gzip.headers.get("content-encoding")).toBe("gzip");
    const ungzip = Bun.gunzipSync(new Uint8Array(await gzip.arrayBuffer()));
    expect(new Uint8Array(ungzip)).toEqual(plain);

    const none = await get("/assets/main.js");
    expect(none.headers.get("content-encoding")).toBeNull();
    expect(none.headers.get("vary")?.toLowerCase()).toBe("accept-encoding");
  });

  test("画像と小さいものは圧縮しない", async () => {
    for (const path of [
      "/assets/apple-touch-icon.png",
      "/assets/favicon.svg",
    ]) {
      const res = await get(path, { "accept-encoding": "gzip, zstd" });
      expect(res.headers.get("content-encoding")).toBeNull();
      expect(res.headers.get("vary")).toBeNull();
    }
  });
});

describe("map.json", () => {
  test("まだ作っていなければ 404、作ったら配り、替われば版も替わる", async () => {
    expect((await get("/map.json")).status).toBe(404);

    const first = {
      generatedAt: "2026-12-01T00:00:00.000Z",
      total: 0,
      properties: [],
    };
    writeMap(server, first);
    const a = await get("/map.json");
    expect(a.status).toBe(200);
    expect(a.headers.get("content-type")).toBe(
      "application/json;charset=utf-8",
    );
    expect(a.headers.get("cache-control")).toBe(REVALIDATE);
    expect(await a.json()).toEqual(first);

    const etag = a.headers.get("etag") ?? "";
    expect((await get("/map.json", { "if-none-match": etag })).status).toBe(
      304,
    );

    // 大きさが変わる書き換え (更新時刻の粒度に頼らない)
    const second = {
      ...first,
      generatedAt: "2026-12-02T00:00:00.000Z",
      total: 10,
    };
    writeMap(server, second);
    const b = await get("/map.json");
    expect(await b.json()).toEqual(second);
    expect(b.headers.get("etag")).not.toBe(etag);
  });
});

describe("配らないもの", () => {
  test("一覧に無いパスは 404", async () => {
    for (const path of [
      "/nope",
      "/assets/",
      "/assets/nope.js",
      "/data/map.json",
      "/server.ts",
      "/package.json",
      "/assets/..%2findex.html",
    ]) {
      const res = await get(path);
      expect(res.status).toBe(404);
      expect(res.headers.get("content-type")).toBe("text/plain;charset=utf-8");
      expect(await res.text()).toBe("Not Found");
    }
  });

  test("HEAD は中身を返さない", async () => {
    const res = await fetch(`${server.url}/assets/main.js`, { method: "HEAD" });
    expect(res.status).toBe(200);
    expect(await res.text()).toBe("");
  });

  test.skipIf(legacy)("/healthz は ok", async () => {
    const res = await get("/healthz");
    expect(res.status).toBe(200);
    expect(await res.text()).toBe("ok");
  });
});
