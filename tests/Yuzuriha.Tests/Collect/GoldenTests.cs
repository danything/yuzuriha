using System.Text.Json;
using Yuzuriha.Collect;

namespace Yuzuriha.Tests.Collect;

/// <summary>
/// 収集を通しで動かし、Bun 版が同じ fixture から作ったもの (Fixtures/golden。tools/golden.ts) と比べる。
/// 生データ・住所検索のキャッシュ・map.json のどれも、JSON として同じになる (map.json の generatedAt を除く)。
/// 全国０円不動産の札と成約済みの除外 (2026-12) で zenkokuzeroen.json・geocode-cache.json・map.json は .NET 版で作り直した
/// </summary>
[TestClass]
public sealed class GoldenTests
{
    static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    static Func<string, string?> Env(params (string, string)[] values) =>
        name => values.FirstOrDefault(v => v.Item1 == name).Item2;

    [TestMethod]
    public async Task 通しで動かすとBun版と同じものができる()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var data = Path.Combine(dir.FullName, "data");
            var log = new StringWriter();
            var stub = new StubHandler(Path.Combine(Fixtures, "http"));
            var code = await Cli.Run(["build"], Env(("FETCH_DELAY_MS", "0"), ("GEOCODE_DELAY_MS", "0")), log, stub, data);
            Assert.AreEqual(0, code, log.ToString());

            var golden = Path.Combine(Fixtures, "golden");
            var names = Directory.GetFiles(golden).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
            Assert.AreSequenceEqual(names, Directory.GetFiles(data).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList());
            foreach (var name in names)
            {
                var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(golden, name!))).RootElement;
                var actual = JsonDocument.Parse(File.ReadAllText(Path.Combine(data, name!))).RootElement;
                AssertSame(Drop(expected, name!), Drop(actual, name!), name!);
            }
            Assert.Contains("map.json 出力完了 (16 件 / うち住所から推定 14 件 / 座標なし 1 件 / 価格で除外 1 件)", log.ToString());
        }
        finally { dir.Delete(true); }
    }

    /// <summary>map.json の generatedAt は作った時刻なので比べない</summary>
    static JsonElement Drop(JsonElement e, string name)
    {
        if (name != "map.json") return e;
        var node = System.Text.Json.Nodes.JsonNode.Parse(e.GetRawText())!.AsObject();
        node.Remove("generatedAt");
        return JsonDocument.Parse(node.ToJsonString()).RootElement;
    }

    /// <summary>違うところを道で示す (どこが違うか分かるように)</summary>
    static void AssertSame(JsonElement expected, JsonElement actual, string path)
    {
        Assert.AreEqual(expected.ValueKind, actual.ValueKind, path);
        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                var keys = expected.EnumerateObject().Select(p => p.Name).ToList();
                Assert.AreSequenceEqual(keys, actual.EnumerateObject().Select(p => p.Name).ToList(), $"{path} の項目");
                foreach (var key in keys) AssertSame(expected.GetProperty(key), actual.GetProperty(key), $"{path}.{key}");
                break;
            case JsonValueKind.Array:
                Assert.AreEqual(expected.GetArrayLength(), actual.GetArrayLength(), $"{path} の数");
                for (var i = 0; i < expected.GetArrayLength(); i++) AssertSame(expected[i], actual[i], $"{path}[{i}]");
                break;
            case JsonValueKind.Number:
                Assert.AreEqual(expected.GetDouble(), actual.GetDouble(), path);
                break;
            default:
                Assert.AreEqual(expected.ToString(), actual.ToString(), path);
                break;
        }
    }
}
