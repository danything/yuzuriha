using System.Text.Json;
using Yuzuriha.Collect.Sources;

namespace Yuzuriha.Tests.Collect;

/// <summary>
/// 取得元の今の形 (2026-12-20 に取ったページそのまま。Fixtures/current) を読めるか。
/// 全国０円不動産は物件ごとの札と状態を zenkoku-status.json (ページから別に書き出したもの) と比べる
/// </summary>
[TestClass]
public sealed class CurrentPageTests
{
    static readonly string Current = Path.Combine(AppContext.BaseDirectory, "Fixtures", "current");

    sealed record Expected(int Page, string Key, string? Mark, string? Status);

    [TestMethod]
    public void 全国０円不動産は成約済みや掲載終了や取引中止を外し商談中を分ける()
    {
        var items = new List<ZenkokuItem>();
        foreach (var page in new[] { 24, 32 }) Zenkoku.ParsePage(File.ReadAllText(Path.Combine(Current, $"zz-{page}.html")), page, items);

        var expected = JsonSerializer.Deserialize<List<Expected>>(
            File.ReadAllText(Path.Combine(Current, "zenkoku-status.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.AreSequenceEqual(expected, [.. items.Select(i => new Expected(i.Page, i.Key, i.Mark, Zenkoku.StatusOf(i)))]);
    }

    [TestMethod]
    [DataRow("※成約済み【秋田県能代市】土地", null, null)]
    [DataRow("※掲載終了【北海道奈井江町①】土地と建物", "成約済み", null)]
    [DataRow("※掲載中止【石川県】土地", "取引中止", null)]
    [DataRow("※成約済み【茨城県小美玉市】土地", "注目", null)]
    [DataRow("【静岡県熱海市】土地", "成約済み", null)]
    [DataRow("※商談中【愛知県】土地", "商談中", "商談中")]
    [DataRow("※再募集【福島県】土地", "注目", "募集中")]
    [DataRow("【福島県天栄村】土地", "NEW", "募集中")]
    [DataRow("※見学は受付終了の後も相談可 土地", null, "募集中")]
    [DataRow("※見学の受付は終了しましたが相談は可能です【愛知県】土地", null, "募集中")]
    public void 頭の印と札のどちらかで決める(string label, string? mark, string? status) =>
        Assert.AreEqual(status, Zenkoku.StatusOf(new ZenkokuItem("1-1", "", label, "2026-12-01", 24, mark)));

    [TestMethod]
    public void 家いちばは今の形のNuxtデータから座標を読む() =>
        Assert.AreEqual(new IeichibaDetail(34.03239, 132.967981, null, false),
            Ieichiba.ParseDetail(File.ReadAllText(Path.Combine(Current, "ie-detail.html")), "P202601102"));

    [TestMethod]
    public void 家いちばはidの違う物件の座標を読まない() =>
        Assert.AreEqual(new IeichibaDetail(null, null, null, false),
            Ieichiba.ParseDetail(File.ReadAllText(Path.Combine(Current, "ie-detail.html")), "P000000000"));

    [TestMethod]
    public void 家いちばの埋め込みデータが壊れていれば古い形を試しログに書く()
    {
        var log = new StringWriter();
        Assert.AreEqual(new IeichibaDetail(33.5, 132.5, "2025-03-04", false), Ieichiba.ParseDetail(
            """<script id="__NUXT_DATA__">[{</script><script>window.__NUXT__={data:[{property:{latitude:"33.5",longitude:"132.5",post_date:"2025-03-04 10:11:12"}}]}</script>""",
            "P1", log));
        Assert.Contains("家いちば: P1 を __NUXT_DATA__ から読めず", log.ToString());
    }

    [TestMethod]
    public void 家いちばの掲載終了は印を立てる()
    {
        var html = """
            <script type="application/json" id="__NUXT_DATA__">[{"property":1},{"latitude":2,"longitude":3,"post_date":4,"is_publication_end":5},"35.5",136.25,"2026-12-01 09:00:00",true]</script>
            """;
        Assert.AreEqual(new IeichibaDetail(35.5, 136.25, "2026-12-01", true), Ieichiba.ParseDetail(html));
        // id を渡したときは id の無いオブジェクトを物件と見なさない (古い形も無いので何も読めない)
        Assert.AreEqual(new IeichibaDetail(null, null, null, false), Ieichiba.ParseDetail(html, "P202601102"));
    }
}
