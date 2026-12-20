/**
 * 画面を ../wwwroot に書き出す (サーバーが実行ファイルに埋め込んで /assets/ で配る)。
 *
 *   bun build.ts [書き出す先]
 *
 * - main.ts は bun build --minify で 1 つにする。maplibre-gl は束ねない。描画の本体は Web Worker で動き、
 *   束ねても worker 用の chunk は結局別に配ることになる。dist の .mjs をそのまま置いて、ページの importmap で解決させる
 * - 見た目の土台は Blades (Pico)。sonae の src/app.css が読むのと同じ部品だけを 1 つにまとめて置く。
 *   どれも `blades` の層 (@layer) に入っているので、styles.css の規則が詳細度に関係なく勝つ
 * - favicon・apple-touch-icon・gsi/ (地理院の注記とスプライト) は手で置いたもの (wwwroot にある)
 */
import { copyFileSync, mkdirSync } from "node:fs";
import { dirname, join, resolve } from "node:path";

const OUT = resolve(process.argv[2] ?? join(import.meta.dir, "../wwwroot"));
mkdirSync(OUT, { recursive: true });

/** パッケージの置き場 (このフォルダか上の node_modules) */
const pkg = (name: string) =>
  dirname(Bun.resolveSync(`${name}/package.json`, import.meta.dir));

// maplibre-gl.mjs は worker のチャンクを相対パスで読むので一緒に置く (6.x の dist に shared のチャンクは無い)
const MAPLIBRE = join(pkg("maplibre-gl"), "dist");
for (const name of [
  "maplibre-gl.mjs",
  "maplibre-gl-worker.mjs",
  "maplibre-gl.css",
]) {
  copyFileSync(join(MAPLIBRE, name), join(OUT, name));
}

const BLADES = join(pkg("@sveti/blades"), "css/layered");
const bladesParts = [
  "variables",
  "layout/document",
  "content/typography",
  "content/link",
  "content/button",
  "content/misc",
  "forms/basics",
  "forms/checkbox-radio-switch",
  "utilities",
];
const bladesCss = await Promise.all(
  bladesParts.map((part) => Bun.file(join(BLADES, `${part}.css`)).text()),
);
await Bun.write(join(OUT, "blades.css"), bladesCss.join("\n"));

const result = await Bun.build({
  entrypoints: [
    join(import.meta.dir, "main.ts"),
    join(import.meta.dir, "styles.css"),
  ],
  outdir: OUT,
  target: "browser",
  minify: true,
  external: ["maplibre-gl"],
});
if (!result.success) {
  for (const log of result.logs) console.error(log);
  process.exit(1);
}

for (const name of [
  "maplibre-gl.mjs",
  "maplibre-gl-worker.mjs",
  "maplibre-gl.css",
  "blades.css",
  "main.js",
  "styles.css",
]) {
  const bytes = new Uint8Array(await Bun.file(join(OUT, name)).arrayBuffer());
  const gz = Bun.gzipSync(bytes).byteLength;
  console.log(
    `  ${name.padEnd(24)} ${(bytes.byteLength / 1024).toFixed(0).padStart(5)}KB (gzip ${(gz / 1024).toFixed(0)}KB)`,
  );
}
