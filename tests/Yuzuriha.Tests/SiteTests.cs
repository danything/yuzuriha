using System.IO.Compression;

namespace Yuzuriha.Tests;

[TestClass]
public sealed class SiteTests
{
    [TestMethod]
    [DataRow("a.html", "text/html;charset=utf-8")]
    [DataRow("gsi/anno.json", "application/json;charset=utf-8")]
    [DataRow("main.js", "text/javascript;charset=utf-8")]
    [DataRow("maplibre-gl.mjs", "text/javascript;charset=utf-8")]
    [DataRow("styles.css", "text/css;charset=utf-8")]
    [DataRow("favicon.svg", "image/svg+xml")]
    [DataRow("std.png", "image/png")]
    [DataRow("x.bin", "application/octet-stream")]
    public void 種類は拡張子から(string name, string type) => Assert.AreEqual(type, Resource.TypeOf(name));

    [TestMethod]
    public void 圧縮するのは1KBからの字だけ()
    {
        Assert.IsTrue(new Resource(new byte[1024], "text/css;charset=utf-8").Compressible);
        Assert.IsFalse(new Resource(new byte[1023], "text/css;charset=utf-8").Compressible);
        Assert.IsFalse(new Resource(new byte[4096], "image/png").Compressible);
        Assert.IsTrue(new Resource(new byte[4096], "image/svg+xml").Compressible);
    }

    [TestMethod]
    public void 圧縮したものを戻すと元と同じ()
    {
        var body = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("譲葉 yuzuriha ", 500)));
        var resource = new Resource(body, "text/plain;charset=utf-8");
        using var zstd = new ZstandardStream(new MemoryStream(resource.Zstd), CompressionMode.Decompress);
        using var gzip = new GZipStream(new MemoryStream(resource.Gzip), CompressionMode.Decompress);
        Assert.AreSequenceEqual(body, ReadAll(zstd));
        Assert.AreSequenceEqual(body, ReadAll(gzip));
    }

    [TestMethod]
    public void mapjsonは替わったときだけ読み直す()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "map.json");
            var map = new MapData(path);
            Assert.IsNull(map.Current());
            File.WriteAllText(path, "{}");
            var first = map.Current();
            Assert.IsNotNull(first);
            Assert.AreSame(first, map.Current());
            File.WriteAllText(path, """{"total":1}""");
            var second = map.Current();
            Assert.IsNotNull(second);
            Assert.AreNotEqual(first.Version, second.Version);
        }
        finally { dir.Delete(true); }
    }

    static byte[] ReadAll(Stream stream)
    {
        using var output = new MemoryStream();
        stream.CopyTo(output);
        return output.ToArray();
    }
}
