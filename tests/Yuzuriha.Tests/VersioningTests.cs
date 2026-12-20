using System.Text;

namespace Yuzuriha.Tests;

[TestClass]
public sealed class VersioningTests
{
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
