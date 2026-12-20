using Yuzuriha.Collect;

namespace Yuzuriha.Tests.Collect;

[TestClass]
public sealed class TextTests
{
    [TestMethod]
    public void タグを落として実体参照を戻す()
    {
        Assert.AreEqual("山形県 尾花沢市 & 延沢", Html.StripTags("<p>山形県&nbsp;<b>尾花沢市</b> &amp; 延沢</p>"));
        // Bun 版は 8 つの実体参照だけ戻していた。今は全部戻る
        Assert.AreEqual("A&B – C’", Html.StripTags("A&#038;B &#8211; C&#8217;"));
    }

    [TestMethod]
    public void keepBreaksで改行を残す() =>
        Assert.AreEqual("一行目\n二行目\n三行目", Html.StripTags("一行目<br>二行目<br />三行目", true));

    [TestMethod]
    [DataRow("<scr<script>ipt>alert(1)</script>", "ipt>alert(1)")]
    [DataRow("本文<script", "本文")]
    [DataRow("1 &lt; 2", "1 < 2")]
    public void タグはブラウザと同じく組んでから字だけを取る(string html, string text) =>
        Assert.AreEqual(text, Html.StripTags(html));

    [TestMethod]
    public void 住所を都道府県と市区町村とそれ以降に割る()
    {
        Assert.AreEqual(new Text.Address("山形県", "尾花沢市", "大字延沢"), Text.SplitAddress("山形県 尾花沢市大字延沢"));
        Assert.AreEqual(new Text.Address("広島県", "世羅郡世羅町", "小国"), Text.SplitAddress("広島県世羅郡世羅町小国"));
        Assert.AreEqual(new Text.Address("北海道", "江別市", "角山"), Text.SplitAddress("北海道江別市角山※注"));
        Assert.AreEqual(new Text.Address("", "", "どこか"), Text.SplitAddress("どこか"));
    }

    [TestMethod]
    [DataRow("０円", 0d)]
    [DataRow("50万円", 500000d)]
    [DataRow("1.2億円", 120000000d)]
    [DataRow("価格 1,500 円", 1500d)]
    [DataRow("0.5万円", 5000d)]
    public void 価格を円に直す(string text, double yen) => Assert.AreEqual(yen, Text.ParsePrice(text));

    [TestMethod]
    public void 価格が読めなければ代わりの値()
    {
        Assert.IsTrue(double.IsNaN(Text.ParsePrice("応相談")));
        Assert.AreEqual(0, Text.ParsePrice(null, 0));
        Assert.AreEqual(0, Text.ParsePrice(".円", 0));
    }

    [TestMethod]
    [DataRow("2025-08-01 12:34:56", "2025-08-01T03:34:56.000Z")]
    [DataRow("2025-08-01T12:34:56", "2025-08-01T03:34:56.000Z")]
    [DataRow("2025-08-01", "2025-07-31T15:00:00.000Z")]
    public void 掲載日はJSTとして読む(string text, string iso) => Assert.AreEqual(iso, Text.JstToIso(text));

    [TestMethod]
    public void 住所を検索に通る形に均す()
    {
        Assert.AreEqual("岡山県井原市美星町", Text.NormalizeAddress("岡山県", "井原市", "美星町（山林）"));
        Assert.AreEqual("岡山県井原市美星町", Text.NormalizeAddress("岡山県", "井原市", "岡山県井原市美星町"));
        Assert.AreEqual("奈良県天理市山田町", Text.NormalizeAddress("奈良県", "天理市", "①山田町 ②福住町"));
        Assert.AreEqual("奈良県天理市山田町", Text.NormalizeAddress("奈良県", "天理市", "山田町、福住町"));
    }

    [TestMethod]
    [DataRow(" 12 ", 12d)]
    [DataRow("1e3", 1000d)]
    [DataRow("0x10", 16d)]
    [DataRow("+5", 5d)]
    [DataRow(".5", 0.5d)]
    [DataRow("", 0d)]
    public void NumberはJavaScriptと同じ(string text, double value) => Assert.AreEqual(value, Js.Number(text));

    [TestMethod]
    [DataRow("1,000")]
    [DataRow("abc")]
    [DataRow(".")]
    public void Numberが読めなければNaN(string text) => Assert.IsTrue(double.IsNaN(Js.Number(text)));

    [TestMethod]
    public void encodeURIComponentと同じ逃がし方() =>
        Assert.AreEqual("%E5%B2%A1%E5%B1%B1%20(a)!*'~-_.", Js.EncodeUriComponent("岡山 (a)!*'~-_."));

    [TestMethod]
    public void base64はbase64urlも読み字でないものは飛ばす()
    {
        Assert.AreEqual("岡山県", System.Text.Encoding.UTF8.GetString(Js.Base64Loose("5bKh5bGx55yM")));
        Assert.AreEqual("岡山県", System.Text.Encoding.UTF8.GetString(Js.Base64Loose("5bKh5bGx 55yM==")));
        Assert.AreSequenceEqual(new byte[] { 0xfb, 0xff }, Js.Base64Loose("-_8"));
    }

    [TestMethod]
    public void 崩れたパーセントは例外() => Assert.ThrowsExactly<FormatException>(() => Js.DecodeUriComponent("%E5%B2"));
}
