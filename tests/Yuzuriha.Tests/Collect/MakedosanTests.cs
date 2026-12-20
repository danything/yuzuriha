using System.Text.Json;
using Yuzuriha.Collect.Sources;

namespace Yuzuriha.Tests.Collect;

/// <summary>Bun 版の sources/makedosan.test.ts を写したもの (実際の記事から物件概要と地図の埋め込みだけを残した fixture)</summary>
[TestClass]
public sealed class MakedosanTests
{
    static readonly JsonElement Fixtures =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "makedosan-map.json"))).RootElement;

    static JsonElement Post(int id) => Fixtures.EnumerateArray().First(p => p.GetProperty("id").GetInt32() == id);

    static string Content(int id) => Post(id).GetProperty("content").GetProperty("rendered").GetString()!;

    [TestMethod]
    public void 埋め込みのpbから場所の名前を読み郵便番号を落とす()
    {
        Assert.AreSequenceEqual(["岡山県井原市美星町宇戸谷"], Makedosan.MapPlacesOf(Content(329)));
        Assert.AreSequenceEqual(["埼玉県入間郡越生町龍ケ谷"], Makedosan.MapPlacesOf(Content(3165)));
    }

    [TestMethod]
    public void 地図が複数あれば全部() =>
        Assert.AreSequenceEqual(["長崎県長崎市松原町", "長崎県長崎市中里町"], Makedosan.MapPlacesOf(Content(359)));

    [TestMethod]
    public void 検索の埋め込みからも読む() =>
        Assert.AreSequenceEqual(["三重県名張市下小波田"], Makedosan.MapPlacesOf(Content(3597)));

    [TestMethod]
    public void pbで読めなければtitleのおおよその位置() =>
        Assert.AreSequenceEqual(["兵庫県赤穂市大津"], Makedosan.MapPlacesOf(
            """<iframe title="おおよその位置（兵庫県赤穂市大津付近）" src="https://www.google.com/maps/embed?origin=mfe&#038;pb=!1m3!2m1!6i14"></iframe>"""));

    [TestMethod]
    public void GoogleマップでないiFrameは読まない() =>
        Assert.IsEmpty(Makedosan.MapPlacesOf(
            """<iframe title="おおよその位置（兵庫県赤穂市大津付近）" src="https://docs.google.com/forms/d/e/x/viewform"></iframe>"""));

    [TestMethod]
    public void 地図が無ければ空() => Assert.IsEmpty(Makedosan.MapPlacesOf("<p>所在：岡山県井原市美星町</p>"));

    [TestMethod]
    [DataRow(329, "岡山県井原市美星町宇戸谷")]
    [DataRow(3165, "埼玉県入間郡越生町龍ケ谷")]
    [DataRow(3597, "三重県名張市下小波田")]
    public void 地図の方が細かければ地図の町名と字を使う(int id, string address) =>
        Assert.AreEqual(address, Makedosan.AddressOf(Post(id)));

    [TestMethod]
    [DataRow(272, "奈良県天理市山田町・福住町")]
    [DataRow(359, "長崎県長崎市松原町・中里町")]
    [DataRow(200, "広島県世羅町")]
    public void 地図の方が粗いか郡の有無が違うだけなら本文のまま(int id, string address) =>
        Assert.AreEqual(address, Makedosan.AddressOf(Post(id)));

    [TestMethod]
    public void 本文が郡を省いていても同じ町なら細かくする() =>
        Assert.AreEqual("広島県世羅町小国", Makedosan.RefineByMap("広島県世羅町", ["広島県世羅郡世羅町小国"]));

    [TestMethod]
    public void 番地は使わず町名と字で止める()
    {
        Assert.AreEqual("岡山県井原市美星町宇戸谷", Makedosan.RefineByMap("岡山県井原市美星町", ["岡山県井原市美星町宇戸谷1234-5"]));
        Assert.AreEqual("岡山県井原市美星町宇戸谷", Makedosan.RefineByMap("岡山県井原市美星町", ["岡山県井原市美星町宇戸谷１２３番地"]));
    }

    [TestMethod]
    public void 別の市町村や続きでない場所は使わない()
    {
        Assert.AreEqual("岡山県井原市美星町", Makedosan.RefineByMap("岡山県井原市美星町", ["岡山県笠岡市美星町宇戸谷"]));
        Assert.AreEqual("岡山県井原市美星町", Makedosan.RefineByMap("岡山県井原市美星町", ["岡山県井原市芳井町吉井"]));
    }
}
