using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Yuzuriha.Collect.Sources;

/// <summary>生データ (data/zenkokuzeroen.json) の 1 件</summary>
/// <param name="Key">b_id と r_id の組が物件を一意にする</param>
/// <param name="Date">一覧に出ている掲載日 (YYYY-MM-DD)</param>
/// <param name="Mark">リンクの後ろの札 (「成約済み」「商談中」「注目」など)。札の無い古い生データは null</param>
public sealed record ZenkokuItem(string Key, string Url, string Label, string? Date, int Page, string? Mark = null);

/// <summary>
/// 全国０円不動産 (一般社団法人全国０円不動産) から物件を取得する。
///
/// 物件は地域ごとの固定ページに埋め込まれていて、1 件が <c>?detail=1&amp;b_id=..&amp;r_id=..</c> へのリンクとして並んでいる。
/// リンクの文字列が「【都道府県市町村】説明…」の形なので、そこから拾う。掲載日はリンクの手前、札 (<c>i.t-icon-tip</c>) はリンクの後ろに出ている。
/// 決まった物件は頭に「※成約済み」「※掲載終了」「※取引中止」などが付き、札も「成約済み」「取引中止」になる。
/// どちらかが成約・終了・中止を示すものは地図に載せない。
///
/// サイトポリシーが「出所を明示することにより、引用、転載複製を行うことができます」と明記している唯一の取得元。
/// </summary>
public sealed partial class Zenkoku : Source
{
    const string Base = "https://zenkokuzeroen-fudosan.com";

    /// <summary>地域ごとの物件ページ</summary>
    static readonly int[] AreaPages = [24, 29, 31, 32, 33, 34, 35, 36];

    public override string Name => "zenkokuzeroen";
    public override string Label => "全国０円不動産";
    public override string Url => "https://zenkokuzeroen-fudosan.com/";
    public override string Command => "zz";

    /// <summary>
    /// 物件のリンクと、その手前に出ている掲載日。文書の順に読み、日付の字を見たらそれを覚えて、
    /// 次の物件のリンクに付ける (1 つの日付は 1 つのリンクにだけ。日付の無いリンクは飛ばす)
    /// </summary>
    public static List<ZenkokuItem> ParsePage(string html, int page, List<ZenkokuItem>? into = null)
    {
        var items = into ?? [];
        string? date = null;
        void Walk(INode node)
        {
            foreach (var child in node.ChildNodes)
            {
                switch (child)
                {
                    case IText t:
                        if (DateText().Matches(t.Data) is { Count: > 0 } dates) date = dates[^1].Value;
                        break;
                    case IElement { LocalName: "a" } a when a.GetAttribute("href") is { } href && href.Contains("detail=1", StringComparison.Ordinal):
                        if (date is { } d)
                        {
                            Add(a, href, d);
                            date = null;
                        }
                        break;
                    case IElement e:
                        Walk(e);
                        break;
                }
            }
        }
        void Add(IElement a, string href, string d)
        {
            var label = Html.TextOf(a);
            var ids = Ids().Match(href);
            // 物件以外のリンクや、説明文の無いものは飛ばす
            if (!ids.Success || label.Length < 10) return;
            var key = $"{ids.Groups[1].Value}-{ids.Groups[2].Value}";
            var mark = a.NextElementSibling is { } tip && tip.ClassList.Contains("t-icon-tip") ? Html.TextOf(tip) : null;
            if (items.All(i => i.Key != key)) items.Add(new ZenkokuItem(key, $"{Base}{href}", label, d, page, mark is { Length: > 0 } ? mark : null));
        }
        Walk(Html.Parse(html));
        return items;
    }

    public override async Task Fetch(Context c)
    {
        var items = new List<ZenkokuItem>();
        foreach (var page in AreaPages)
        {
            ParsePage(await c.Fetcher.GetText($"{Base}/pages/{page}/", $"全国０円不動産 pages/{page}"), page, items);
            await c.Fetcher.Sleep();
        }
        c.SaveRaw(Name, items, CollectJson.Default.ListZenkokuItem);
    }

    List<ZenkokuItem> Read(Context c) => c.ReadRaw(Name, CollectJson.Default.ListZenkokuItem);

    /// <summary>「※成約済み【徳島県三好市池田町】…」の【】から所在地を取り出す</summary>
    static Text.Address LocationOf(string label) =>
        Text.SplitAddress(Bracket().Match(label) is { Success: true } m ? m.Groups[1].Value : "");

    static string AddressOf(ZenkokuItem item)
    {
        var a = LocationOf(item.Label);
        return a.Prefecture.Length == 0 ? "" : Text.NormalizeAddress(a.Prefecture, a.City, a.Rest);
    }

    /// <summary>
    /// 地図に出す状態。頭の「※…」と札のどちらかが成約・終了・中止なら null (載せない)、商談中なら「商談中」、
    /// ほか (「※再募集」や札の「注目」「NEW」) は募集中
    /// </summary>
    public static string? StatusOf(ZenkokuItem item)
    {
        string[] marks = [Prefix().Match(item.Label).Groups[1].Value, item.Mark ?? ""];
        if (marks.Any(m => Closed().IsMatch(m))) return null;
        return marks.Any(m => m.Contains("商談", StringComparison.Ordinal)) ? "商談中" : "募集中";
    }

    public override IEnumerable<string> AddressesOf(Context c) =>
        Read(c).Where(item => StatusOf(item) is not null).Select(AddressOf);

    public override Converted ToMapProperties(Context c, IReadOnlyDictionary<string, GeoHit?> geo)
    {
        var properties = new List<MapProperty>();
        int unmapped = 0, closed = 0;

        foreach (var item in Read(c))
        {
            if (StatusOf(item) is not { } status)
            {
                closed++;
                continue;
            }
            var address = AddressOf(item);
            if ((address.Length > 0 ? geo.GetValueOrDefault(address) : null) is not { } hit)
            {
                unmapped++;
                continue;
            }

            var a = LocationOf(item.Label);
            var title = Js.Trim(Prefix().Replace(item.Label, ""));

            properties.Add(new MapProperty
            {
                Id = $"zz:{item.Key}",
                Source = Name,
                Url = item.Url,
                Title = title,
                Status = status,
                Type = BuildingWords().IsMatch(title) ? "土地・建物" : LandWords().IsMatch(title) ? "土地のみ" : "その他",
                Prefecture = a.Prefecture,
                City = a.City,
                Address = a.Rest,
                Lat = hit.Lat,
                Lng = hit.Lng,
                Price = 0,
                PublishedAt = Text.JstToIso(item.Date ?? "2020-01-01"),
                Approx = hit.Title,
            });
        }

        if (closed > 0) c.Log.WriteLine($"全国０円不動産: 成約済み・掲載終了などで除外 {closed} 件");
        return new(properties, unmapped);
    }

    [GeneratedRegex("[0-9]{4}-[0-9]{2}-[0-9]{2}")]
    private static partial Regex DateText();

    [GeneratedRegex("b_id=([0-9]+)&r_id=([0-9]+)")]
    private static partial Regex Ids();

    [GeneratedRegex("【(.+?)】")]
    private static partial Regex Bracket();

    /// <summary>頭の「※成約済み」など (【 の手前まで。印は短いので 10 字まで。長い本文を印と見なさない)</summary>
    [GeneratedRegex("^\\s*※([^【]{0,10})(?=【)")]
    private static partial Regex Prefix();

    [GeneratedRegex("成約|終了|中止")]
    private static partial Regex Closed();

    [GeneratedRegex("建物|空き家|住宅|マンション")]
    private static partial Regex BuildingWords();

    [GeneratedRegex("土地|山林|農地|田畑|原野|宅地")]
    private static partial Regex LandWords();
}
