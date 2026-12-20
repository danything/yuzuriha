/**
 * Bun 版の配信 (server.ts) のための assets/ を作る。移行の途中だけ。
 * 画面の元は .NET 版と同じ src/Yuzuriha/client と src/Yuzuriha/wwwroot。そこへ書き出してから assets/ に写す。
 */
import { cpSync, rmSync } from "node:fs";

await import("./src/Yuzuriha/client/build.ts");
rmSync("assets", { recursive: true, force: true });
cpSync("src/Yuzuriha/wwwroot", "assets", { recursive: true });
console.log("assets/ に写しました");
