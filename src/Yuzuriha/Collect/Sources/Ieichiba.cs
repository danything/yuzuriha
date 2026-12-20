using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Yuzuriha.Collect.Sources;

/// <summary>生データ (data/ieichiba.json) の 1 件。並びは Bun 版と同じ</summary>
public sealed record IeichibaItem(
    string Id, string Url, string Title, double Price, string Address, string? Category, string? Image,
    double? Lat, double? Lng, string? PostDate);

/// <summary>
/// 家いちば (空き家売ります掲示板) から物件を取得する。
///
/// 一覧は「100万円未満」のタグページ。SPA だが HTML はサーバ側で組まれているのでブラウザは要らない。
/// カードには価格と所在地しか無いので、対象になった物件だけ詳細ページを開いて座標と掲載日を拾う
/// (Nuxt の埋め込みデータに入っている)。
///
/// 有償の物件が大半を占めるサイトなので、既定では価格 0 円のものだけ地図に載せる。
/// </summary>
public sealed partial class Ieichiba : Source
{
    const string Base = "https://ieichiba.com";

    /// <summary>0 円〜100 万円未満のタグ。ここから価格で絞る</summary>
    const string ListPath = "/tags/0-100manyen";
    const int MaxPages = 30;

    public override string Name => "ieichiba";
    public override string Label => "家いちば";
    public override string Url => "https://ieichiba.com/";
    public override string Command => "ie";

    sealed record Card(string Id, string Url, string Title, double Price, string Address, string? Category, string? Image);

    /// <summary>
    /// 一覧ページの物件カード (<c>&lt;a href="/project/…"&gt;</c>) を読む。
    /// 価格・所在地・カテゴリは要素の頭の字 (所在地の要素の中に価格の要素が入っている)
    /// </summary>
    static List<Card> ParseCards(string html)
    {
        var cards = new List<Card>();
        foreach (var a in Html.Parse(html).QuerySelectorAll("a[href^=\"/project/\"]"))
        {
            var href = a.GetAttribute("href")!["/project/".Length..];
            var id = (a.HasAttribute("data-property-id") ? a : a.QuerySelector("[data-property-id]"))?.GetAttribute("data-property-id");
            var priceText = FirstLead(a, "property__list-item-price");
            if (href.Length == 0 || string.IsNullOrEmpty(id) || priceText is null) continue;

            cards.Add(new Card(
                id,
                $"{Base}/project/{href}",
                Html.Clean(a.QuerySelectorAll("h3").Select(Html.PlainText).FirstOrDefault(t => t is { Length: > 0 }) ?? ""),
                Text.ParsePrice(priceText),
                Html.Clean(FirstLead(a, "property__list-item-address") ?? ""),
                Html.Clean(FirstLead(a, "categories__item") ?? "") is { Length: > 0 } category ? category : null,
                a.QuerySelectorAll("img[src]").Select(img => img.GetAttribute("src")).FirstOrDefault(s => s is { Length: > 0 })));
        }
        return cards;
    }

    /// <summary>class にその名前を含む要素のうち、頭に字のある最初のもの</summary>
    static string? FirstLead(IElement root, string className) =>
        root.QuerySelectorAll($"[class*=\"{className}\"]").Select(Html.LeadText).FirstOrDefault(t => t.Length > 0);

    /// <summary>詳細ページの Nuxt データ (スクリプトの中の字) から座標と掲載日を取る</summary>
    static (double? Lat, double? Lng, string? PostDate) ParseDetail(string html)
    {
        static double? Coord(Match m)
        {
            if (!m.Success) return null;
            var v = Js.Number(m.Groups[1].Value);
            return double.IsFinite(v) ? v : null;
        }
        var date = PostDate().Match(html);
        return (Coord(Latitude().Match(html)), Coord(Longitude().Match(html)), date.Success ? date.Groups[1].Value : null);
    }

    public override async Task Fetch(Context c)
    {
        var cards = new List<Card>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var path = page == 1 ? ListPath : $"{ListPath}/page/{page}";
            var found = ParseCards(await c.Fetcher.GetText($"{Base}{path}", $"家いちば {path}"));
            if (found.Count == 0) break;
            cards.AddRange(found);
            await c.Fetcher.Sleep();
        }

        // 大半は有償なので、対象になったものだけ詳細を開く
        var max = c.Limits.IeMaxPrice;
        var targets = cards.Where(card => double.IsFinite(card.Price) && card.Price <= max).ToList();
        c.Log.WriteLine($"家いちば: 一覧 {cards.Count} 件 / {max.ToString("N0", CultureInfo.InvariantCulture)}円以下 {targets.Count} 件");

        var items = new List<IeichibaItem>();
        foreach (var card in targets)
        {
            await c.Fetcher.Sleep();
            var path = card.Url.StartsWith(Base, StringComparison.Ordinal) ? card.Url[Base.Length..] : card.Url;
            var (lat, lng, postDate) = ParseDetail(await c.Fetcher.GetText($"{Base}{path}", $"家いちば {path}"));
            items.Add(new IeichibaItem(card.Id, card.Url, card.Title, card.Price, card.Address, card.Category, card.Image, lat, lng, postDate));
        }

        c.SaveRaw(Name, items, CollectJson.Default.ListIeichibaItem);
    }

    List<IeichibaItem> Read(Context c) => c.ReadRaw(Name, CollectJson.Default.ListIeichibaItem);

    static bool HasCoords(IeichibaItem item) => item.Lat is { } lat && double.IsFinite(lat) && item.Lng is { } lng && double.IsFinite(lng);

    static string QueryOf(IeichibaItem item)
    {
        var a = Text.SplitAddress(item.Address);
        return Text.NormalizeAddress(a.Prefecture, a.City, a.Rest);
    }

    /// <summary>詳細ページに座標が無かったものだけ住所検索に回す</summary>
    public override IEnumerable<string> AddressesOf(Context c) =>
        Read(c).Where(item => !HasCoords(item)).Select(QueryOf).Where(q => q.Length > 0);

    public override Converted ToMapProperties(Context c, IReadOnlyDictionary<string, GeoHit?> geo)
    {
        var properties = new List<MapProperty>();
        var unmapped = 0;

        foreach (var item in Read(c))
        {
            var a = Text.SplitAddress(item.Address);
            double lat, lng;
            string? approx = null;
            if (HasCoords(item)) (lat, lng) = (item.Lat!.Value, item.Lng!.Value);
            else if (geo.GetValueOrDefault(QueryOf(item)) is { } hit) (lat, lng, approx) = (hit.Lat, hit.Lng, hit.Title);
            else
            {
                unmapped++;
                continue;
            }

            properties.Add(new MapProperty
            {
                Id = $"ie:{item.Id}",
                Source = Name,
                Url = item.Url,
                Title = item.Title,
                // 掲載が続いているものだけ一覧に出るので募集中として扱う
                Status = "募集中",
                Type = BuildingWords().IsMatch($"{item.Title} {item.Category}") ? "土地・建物" : "土地のみ",
                Prefecture = a.Prefecture,
                City = a.City,
                Address = a.Rest,
                Lat = lat,
                Lng = lng,
                Price = item.Price,
                Notes = item.Category is { } category ? [category] : [],
                PublishedAt = Text.JstToIso(item.PostDate ?? "2020-01-01"),
                Image = item.Image,
                Approx = approx,
            });
        }

        return new(properties, unmapped);
    }

    [GeneratedRegex("latitude:\"([-0-9.]+)\"")]
    private static partial Regex Latitude();

    [GeneratedRegex("longitude:\"([-0-9.]+)\"")]
    private static partial Regex Longitude();

    [GeneratedRegex("post_date:\"([0-9]{4}-[0-9]{2}-[0-9]{2})")]
    private static partial Regex PostDate();

    [GeneratedRegex("古民家|空き家|一軒家|住宅|建物|マンション")]
    private static partial Regex BuildingWords();
}
