/**
 * 収集の golden を Bun 版 (build.ts と sources/) で作る。.NET 版の試験 (CollectTests) が同じ fixture から
 * 同じものを作るかを比べる。移し終えて Bun 版を消したあとは、作った golden がそのまま期待値として残る。
 *
 *   bun tools/golden.ts
 *
 * 外へは出ない: fetch を差し替え、fixture (tests/Yuzuriha.Tests/Fixtures/http/routes.json) から返す。
 * 国土地理院の住所検索は問い合わせの字から決まった座標を作って返し、返したものを gsi.json に書く (.NET 版の試験はそれを返す)。
 */
import { cpSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";

process.env.FETCH_DELAY_MS = "0";
process.env.GEOCODE_DELAY_MS = "0";

const root = resolve(import.meta.dir, "..");
const fixtures = join(root, "tests/Yuzuriha.Tests/Fixtures");
const http = join(fixtures, "http");
type Route = {
  method: string;
  url: string;
  body?: unknown;
  headers?: Record<string, string>;
  status?: number;
  file: string;
};
const routes: Route[] = await Bun.file(join(http, "routes.json")).json();
const gsi: Record<string, unknown> = {};
const GSI = "https://msearch.gsi.go.jp/address-search/AddressSearch?q=";

/** 問い合わせの字から決まる座標。「見つからない」を含むものと、2 つに 1 つの郡は無しにする */
function geocode(query: string): unknown[] {
  let h = 0;
  for (const c of query) h = (h * 31 + (c.codePointAt(0) ?? 0)) % 1_000_003;
  if (query.includes("見つからない") || (query.includes("郡") && h % 2 === 0))
    return [];
  return [
    {
      geometry: { coordinates: [130 + (h % 977) / 100, 31 + (h % 1000) / 100] },
      properties: { title: `${query.slice(0, Math.max(4, query.length - 2))}` },
    },
  ];
}

globalThis.fetch = (async (
  input: string | URL | Request,
  init?: RequestInit,
) => {
  const url = String(input);
  const method = init?.method ?? "GET";
  if (url.startsWith(GSI)) {
    const q = decodeURIComponent(url.slice(GSI.length));
    gsi[q] = geocode(q);
    return Response.json(gsi[q]);
  }
  const body = init?.body ? JSON.parse(String(init.body)) : undefined;
  const route = routes.find(
    (r) =>
      r.method === method &&
      r.url === url &&
      JSON.stringify(r.body) === JSON.stringify(body),
  );
  if (route) {
    return new Response(await Bun.file(join(http, route.file)).text(), {
      status: route.status ?? 200,
      headers: route.headers,
    });
  }
  // フィールドマッチングの載っていない都道府県は 0 件
  if (url.startsWith("https://fieldmatching.klc1809.com/api/property/search")) {
    return Response.json({
      success: true,
      data: { current_page: 1, last_page: 1, total: 0, data: [] },
    });
  }
  return new Response("Not Found", { status: 404 });
}) as typeof fetch;

const work = mkdtempSync(join(tmpdir(), "yuzuriha-golden-"));
mkdirSync(join(work, "data"));
process.chdir(work);
const { runBuild } = await import(join(root, "build.ts"));
await runBuild();

writeFileSync(join(http, "gsi.json"), `${JSON.stringify(gsi, null, 1)}\n`);
const golden = join(fixtures, "golden");
rmSync(golden, { recursive: true, force: true });
cpSync(join(work, "data"), golden, { recursive: true });
rmSync(work, { recursive: true, force: true });
console.log(`golden: ${golden}`);
