using System.Text;

namespace Yuzuriha.Tests;

[TestClass]
public sealed class VersioningTests
{
    [TestMethod]
    public void 引用符で囲んだassetsのURLに版を足す()
    {
        var html = string.Join('\n',
            """<link rel="stylesheet" href="./assets/styles.css" />""",
            """{ "imports": { "maplibre-gl": "./assets/maplibre-gl.mjs" } }""",
            """<script type="module" src='./assets/main.js'></script>""");
        Assert.AreEqual(
            string.Join('\n',
                """<link rel="stylesheet" href="./assets/styles.css?v=v-styles.css" />""",
                """{ "imports": { "maplibre-gl": "./assets/maplibre-gl.mjs?v=v-maplibre-gl.mjs" } }""",
                """<script type="module" src='./assets/main.js?v=v-main.js'></script>"""),
            Versioning.StampAssetUrls(html, name => $"v-{name}"));
    }

    [TestMethod]
    public void 配っていない名前と既に版の付いたURLは触らない()
    {
        const string html = """<a href="./assets/missing.js"></a><a href="./assets/main.js?v=x"></a>""";
        Assert.AreEqual(html, Versioning.StampAssetUrls(html, _ => null));
        Assert.AreEqual(html, Versioning.StampAssetUrls(html, n => n == "main.js" ? "y" : null));
    }

    [TestMethod]
    public void 今の版のURLだけ長くキャッシュさせる()
    {
        Assert.AreEqual(Versioning.Immutable, Versioning.AssetCacheControl("abc", "abc"));
        Assert.AreEqual(Versioning.Revalidate, Versioning.AssetCacheControl("old", "abc"));
        Assert.AreEqual(Versioning.Revalidate, Versioning.AssetCacheControl(null, "abc"));
        Assert.AreEqual(Versioning.Revalidate, Versioning.AssetCacheControl("", "abc"));
    }

    [TestMethod]
    public void 版は中身から作りURLにそのまま入る字だけ()
    {
        var a = Versioning.Digest("a"u8);
        Assert.AreEqual(a, Versioning.Digest(Encoding.UTF8.GetBytes("a")));
        Assert.AreNotEqual(a, Versioning.Digest("b"u8));
        Assert.MatchesRegex(@"^[\w-]{16}$", a);
        // Bun 版 (Bun.CryptoHasher の base64url の頭 16 字) と同じ値。今の URL と ETag をそのまま引き継ぐ
        Assert.AreEqual("ypeBEsobvcr6wjGz", a);
    }
}
