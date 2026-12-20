using System.Text;
using System.Text.RegularExpressions;

namespace Yuzuriha.Tests;

[TestClass]
public sealed partial class AssetsTests
{
    [TestMethod]
    public void 画面のファイルは下のフォルダまで埋め込まれている()
    {
        var assets = Assets.Load();
        foreach (var name in new[] { "main.js", "styles.css", "blades.css", "maplibre-gl.mjs", "maplibre-gl-worker.mjs", "maplibre-gl.css", "favicon.svg", "apple-touch-icon.png", "gsi/anno.json", "gsi/sprite/std.png", "gsi/sprite/std@2x.json" })
            Assert.IsTrue(assets.ContainsKey(name), name);
    }

    [TestMethod]
    public async Task ページが読むassetsにはどれも今の中身の版が付く()
    {
        var assets = Assets.Load();
        var html = Encoding.UTF8.GetString((await Assets.Page(assets)).Body);
        var refs = Stamped().Matches(html);
        Assert.IsGreaterThan(5, refs.Count);
        foreach (Match m in refs) Assert.AreEqual(assets[m.Groups[1].Value].Version, m.Groups[2].Value, m.Value);
        Assert.DoesNotMatchRegex(@"[""']\./assets/[^""'?]+[""']", html);
        Assert.Contains("""{ "imports": { "maplibre-gl": "./assets/maplibre-gl.mjs?v=""", html);
        // 日本語は字のまま (&#x..; にしない)
        Assert.Contains("<title>譲葉</title>", html);
        Assert.StartsWith("<!doctype html>", html);
    }

    [GeneratedRegex("""["']\./assets/([^"'?]+)\?v=([^"']+)["']""")]
    private static partial Regex Stamped();
}
