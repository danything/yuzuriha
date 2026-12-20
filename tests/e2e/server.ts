/**
 * 試験の相手のサーバーを立てる。Bun 版から移すときに新旧で同じ試験を流したので、
 * 外から HTTP で叩くだけにしている。
 *
 *   YUZURIHA_BIN   動かす実行ファイル (移行のときは `bun /app/server.ts` も流して新旧を比べた)
 *
 * 作業のフォルダは毎回新しく作り、data/ には試験の map.json だけを置く (本物の data/ は触らない)。
 */
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

export type Server = { url: string; dir: string; stop: () => void };

export async function start(): Promise<Server> {
  const bin = process.env.YUZURIHA_BIN;
  if (!bin)
    throw new Error("YUZURIHA_BIN に試すサーバーのコマンドを入れてください");
  const dir = mkdtempSync(join(tmpdir(), "yuzuriha-e2e-"));
  mkdirSync(join(dir, "data"));
  const port = 20000 + Math.floor(Math.random() * 20000);
  const proc = Bun.spawn([bin], {
    cwd: dir,
    env: { ...process.env, PORT: String(port) },
    stdout: "ignore",
    stderr: "inherit",
  });
  const url = `http://127.0.0.1:${port}`;
  for (let i = 0; i < 200; i++) {
    try {
      await fetch(`${url}/index.html`);
      return {
        url,
        dir,
        stop: () => {
          proc.kill();
          rmSync(dir, { recursive: true, force: true });
        },
      };
    } catch {
      await Bun.sleep(50);
    }
  }
  proc.kill();
  throw new Error(`${bin} が ${url} で待ち受けませんでした`);
}

export function writeMap(server: Server, value: unknown): void {
  writeFileSync(join(server.dir, "data", "map.json"), JSON.stringify(value));
}
