/**
 * 収集のサブコマンド (`json`) を外から動かす。生データ (Bun 版で作った golden) から map.json を作り、
 * golden の map.json と同じになるか (作った時刻を除く)。Bun 版と .NET 版の両方に同じものを流す。
 */
import { expect, test } from "bun:test";
import { cpSync, mkdirSync, mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const golden = join(import.meta.dir, "../tests/Yuzuriha.Tests/Fixtures/golden");

test("生データから map.json を作る", async () => {
  const bin = process.env.YUZURIHA_BIN;
  if (!bin) throw new Error("YUZURIHA_BIN に試すコマンドを入れてください");
  const dir = mkdtempSync(join(tmpdir(), "yuzuriha-collect-"));
  try {
    mkdirSync(join(dir, "data"));
    cpSync(golden, join(dir, "data"), {
      recursive: true,
      filter: (path) => !path.endsWith("map.json"),
    });
    const proc = Bun.spawnSync([...bin.split(" "), "json"], { cwd: dir });
    expect(proc.exitCode).toBe(0);
    expect(proc.stdout.toString()).toContain(
      "map.json 出力完了 (19 件 / うち住所から推定 17 件 / 座標なし 1 件 / 価格で除外 1 件)",
    );
    const made = await Bun.file(join(dir, "data/map.json")).json();
    const expected = await Bun.file(join(golden, "map.json")).json();
    expect(made.generatedAt).toMatch(
      /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/,
    );
    expect({ ...made, generatedAt: "" }).toEqual({
      ...expected,
      generatedAt: "",
    });
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
