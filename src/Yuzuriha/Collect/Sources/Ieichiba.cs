using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace Yuzuriha.Collect.Sources;

/// <summary>生データ (data/ieichiba.json) の 1 件。並びは Bun 版と同じ</summary>
public sealed record IeichibaItem(
    string Id, string Url, string Title, double Price, string Address, string? Category, string? Image,
    double? Lat, double? Lng, string? PostDate);

/// <summary>詳細ページから読むもの。<paramref name="Ended"/> は掲載終了・掲載停止</summary>
public sealed record IeichibaDetail(double? Lat, double? Lng, string? PostDate, bool Ended);

/// <summary>
/// 家いちば (空き家売ります掲示板) から物件を取得する。
///
/// 一覧は「100万円未満」のタグページ。SPA だが HTML はサーバ側で組まれているのでブラウザは要らない。
/// カードには価格と所在地しか無いので、対象になった物件だけ詳細ページを開いて座標と掲載日を拾う
/// (Nuxt の埋め込みデータに入っている。掲載終了・停止のものは外す)。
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

    /// <summary>
    /// 詳細ページの Nuxt の埋め込みデータから座標と掲載日を取る。今の形 (Nuxt 3) は <c>script#__NUXT_DATA__</c> の JSON、
    /// 古い形 (Nuxt 2) は <c>window.__NUXT__</c> のスクリプトの中の字。<paramref name="id"/> を渡せば、その id の物件だけを読む。
    /// 今の形で読めず古い形に落ちたときは <paramref name="log"/> に 1 行書く (ページの形が変わったことに気づけるように)
    /// </summary>
    public static IeichibaDetail ParseDetail(string html, string? id = null, TextWriter? log = null)
    {
        if (FromNuxtData(html, id) is { } detail) return detail;
        log?.WriteLine($"家いちば: {id ?? "詳細ページ"} を __NUXT_DATA__ から読めず、古い形 (window.__NUXT__) で読む");
        return FromNuxtScript(html);
    }

    /// <summary>
    /// Nuxt 3 の埋め込みデータは値を 1 本の配列に並べ、オブジェクトの値は配列の位置を指す (devalue の形)。
    /// latitude と longitude を持つオブジェクト (id が合うもの) が物件 (2026-12 の時点で 1 つだけ)。掲載日の項目は今の形には無い。
    /// 読めない JSON なら古い形を試す
    /// </summary>
    static IeichibaDetail? FromNuxtData(string html, string? id)
    {
        if (Html.Parse(html).GetElementById("__NUXT_DATA__")?.TextContent is not { Length: > 0 } text) return null;
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch (JsonException) { return null; }
        using var owned = doc;
        var values = doc.RootElement;
        if (values.ValueKind != JsonValueKind.Array) return null;
        var count = values.GetArrayLength();

        foreach (var e in values.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("latitude", out _) || !e.TryGetProperty("longitude", out _)) continue;
            JsonElement? Value(string name) =>
                e.TryGetProperty(name, out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt32(out var i) && i >= 0 && i < count
                    ? values[i] : null;
            if (id is not null && (Value("id") is not { ValueKind: JsonValueKind.String } got || got.GetString() != id)) continue;
            double? Coord(string name)
            {
                var v = Value(name) switch
                {
                    { ValueKind: JsonValueKind.Number } n => n.GetDouble(),
                    { ValueKind: JsonValueKind.String } t => Js.Number(t.GetString()!),
                    _ => double.NaN,
                };
                return double.IsFinite(v) ? v : null;
            }
            var date = Value("post_date") is { ValueKind: JsonValueKind.String } d && DateHead().Match(d.GetString()!) is { Success: true } m ? m.Value : null;
            var ended = Value("is_publication_end")?.ValueKind == JsonValueKind.True || Value("is_publication_suspension")?.ValueKind == JsonValueKind.True;
            return new IeichibaDetail(Coord("latitude"), Coord("longitude"), date, ended);
        }
        return null;
    }

    static IeichibaDetail FromNuxtScript(string html)
    {
        static double? Coord(Match m)
        {
            if (!m.Success) return null;
            var v = Js.Number(m.Groups[1].Value);
            return double.IsFinite(v) ? v : null;
        }
        var date = PostDate().Match(html);
        return new(Coord(Latitude().Match(html)), Coord(Longitude().Match(html)), date.Success ? date.Groups[1].Value : null, false);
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
        var ended = 0;
        foreach (var card in targets)
        {
            await c.Fetcher.Sleep();
            var path = card.Url.StartsWith(Base, StringComparison.Ordinal) ? card.Url[Base.Length..] : card.Url;
            var detail = ParseDetail(await c.Fetcher.GetText($"{Base}{path}", $"家いちば {path}"), card.Id, c.Log);
            if (detail.Ended)
            {
                ended++;
                continue;
            }
            items.Add(new IeichibaItem(card.Id, card.Url, card.Title, card.Price, card.Address, card.Category, card.Image, detail.Lat, detail.Lng, detail.PostDate));
        }
        if (ended > 0) c.Log.WriteLine($"家いちば: 掲載終了・停止で除外 {ended} 件");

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

    // 古い形 (Nuxt 2) の window.__NUXT__
    [GeneratedRegex("latitude:\"([-0-9.]+)\"")]
    private static partial Regex Latitude();

    [GeneratedRegex("longitude:\"([-0-9.]+)\"")]
    private static partial Regex Longitude();

    [GeneratedRegex("post_date:\"([0-9]{4}-[0-9]{2}-[0-9]{2})")]
    private static partial Regex PostDate();

    [GeneratedRegex("^[0-9]{4}-[0-9]{2}-[0-9]{2}")]
    private static partial Regex DateHead();

    [GeneratedRegex("古民家|空き家|一軒家|住宅|建物|マンション")]
    private static partial Regex BuildingWords();
}
