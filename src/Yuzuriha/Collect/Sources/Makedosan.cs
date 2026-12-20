using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Yuzuriha.Collect.Sources;

/// <summary>
/// 負動産の掲示板 (合同会社 負動産の窓口) から物件を取得する。
///
/// WordPress の REST API がそのまま開いているので、カテゴリ指定で投稿を取るだけ。1 リクエスト 100 件まで。認証は不要。
///
/// 掲載は「住所については現地見学の際にご案内します」という方針で、番地は伏せられている。
/// 座標も無いので、公開されている大字までの住所を住所検索で引いて地図に置く。
///
/// 一部の記事には Google マップの埋め込みがあり、本文より細かい町名・字が載っている
/// (本文は「美星町」、地図は「美星町宇戸谷」など)。地図の場所の名前は iframe の pb パラメータに base64 で
/// 入っているので、本文の住所を細かくできるときだけそれを使う。地図の中心の座標は場所 (町・字) の中心で
/// 物件の位置ではないので使わず、名前を引き直す。
/// </summary>
public sealed partial class Makedosan : Source
{
    const string Base = "https://souzokutochi-kokkokizoku.com/deflug";

    /// <summary>カテゴリ ID が掲載状況を表す。取るのは ID の小さい順 (Bun 版の Object.keys と同じ)</summary>
    static readonly (int Id, string Status)[] Categories = [(41, "成約済み"), (42, "商談中"), (43, "募集中")];

    public override string Name => "makedosan";
    public override string Label => "負動産の掲示板";
    public override string Url => "https://souzokutochi-kokkokizoku.com/deflug/";
    public override string Command => "md";

    public override async Task Fetch(Context c)
    {
        var posts = new List<JsonElement>();
        foreach (var (category, status) in Categories)
        {
            var label = $"負動産の掲示板 {status}";
            var id = category.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var first = await c.Fetcher.WpPosts(Base, [("categories", id), ("page", "1")], label);
            posts.AddRange(first.Posts);
            for (var page = 2; page <= first.TotalPages; page++)
            {
                await c.Fetcher.Sleep();
                var next = await c.Fetcher.WpPosts(Base, [("categories", id), ("page", page.ToString(System.Globalization.CultureInfo.InvariantCulture))], label);
                posts.AddRange(next.Posts);
            }
            c.Log.WriteLine($"  {status}: {first.Posts.Count} 件〜");
            await c.Fetcher.Sleep();
        }
        c.SaveRaw(Name, posts);
    }

    /* ---------- 本文の解析 ---------- */

    /// <summary>記事は &lt;h2&gt;見出し&lt;/h2&gt;&lt;p&gt;値&lt;/p&gt; の繰り返しになっている。値は行ごとに読むので改行を残す</summary>
    static Dictionary<string, string> Sections(string html)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (heading, body) in Html.Sections(Html.Parse(html), "h2", keepBreaks: true))
            map[heading.Replace("【", "", StringComparison.Ordinal).Replace("】", "", StringComparison.Ordinal)] = body;
        return map;
    }

    /// <summary>
    /// 埋め込みの Google マップが指す場所の名前。郵便番号は落とす。
    /// src は <c>/maps/embed?pb=…!2z&lt;base64 の名前&gt;!…</c> (場所の埋め込み) か
    /// <c>/maps/embed?origin=mfe&amp;pb=!1m3!2m1!1z&lt;base64 の名前&gt;!…</c> (検索の埋め込み) の形。
    /// 名前が読めないときは title の「おおよその位置（…付近）」を使う
    /// </summary>
    public static List<string> MapPlacesOf(string html)
    {
        var places = new List<string>();
        foreach (var frame in Html.Parse(html).QuerySelectorAll("iframe"))
        {
            var src = frame.GetAttribute("src") ?? "";
            if (!src.StartsWith("https://www.google.com/maps/embed?", StringComparison.Ordinal)) continue;
            // 場所の名前は !2z、検索の言葉は !1z
            var pb = Pb().Match(src) is { Success: true } m ? m.Groups[1].Value : "";
            var encoded = PlaceName().Match(pb) is { Success: true } p ? p.Groups[1].Value
                : SearchWords().Match(pb) is { Success: true } s ? s.Groups[1].Value : null;
            var name = "";
            if (encoded is not null)
            {
                try
                {
                    // 埋め込みによって base64 と base64url のどちらもある
                    name = Encoding.UTF8.GetString(Js.Base64Loose(Js.DecodeUriComponent(encoded)));
                }
                catch (FormatException)
                {
                    name = "";
                }
            }
            if (name.Length == 0 || name.Contains('\uFFFD', StringComparison.Ordinal))
                name = Approximate().Match(frame.GetAttribute("title") ?? "") is { Success: true } t ? t.Groups[1].Value : "";
            name = Js.CollapseSpace(PostalCode().Replace(name, ""), "");
            // 壊れた base64 は置換文字になる。そういう名前は使わない
            if (name.Length > 0 && !name.Contains('\uFFFD', StringComparison.Ordinal)) places.Add(name);
        }
        return places;
    }

    /// <summary>本文は郡を省くことがある (「世羅町」と「世羅郡世羅町」)</summary>
    static bool SameCity(string a, string b) =>
        a == b || a.EndsWith($"郡{b}", StringComparison.Ordinal) || b.EndsWith($"郡{a}", StringComparison.Ordinal);

    /// <summary>
    /// 本文の住所を地図の場所の名前で細かくする。同じ市区町村で、本文の続きになっているときだけ使う
    /// (地図の方が粗い・別の場所なら本文のまま)。掲載の方針に合わせて町名・字までに留め、数字 (番地・号) 以降は使わない
    /// </summary>
    public static string RefineByMap(string address, IEnumerable<string> places)
    {
        var b = Text.SplitAddress(address);
        foreach (var place in places)
        {
            var map = Text.SplitAddress(place);
            if (map.Prefecture != b.Prefecture || !SameCity(map.City, b.City)) continue;
            var rest = Banchi().Split(map.Rest)[0];
            if (rest.Length > b.Rest.Length && rest.StartsWith(b.Rest, StringComparison.Ordinal))
                return $"{b.Prefecture}{b.City}{rest}";
        }
        return address;
    }

    /// <summary>表記ゆれが多いので、住所は本文とタイトルの両方から拾う。地図があればそれで細かくする</summary>
    public static string AddressOf(JsonElement post)
    {
        var posted = PostedAddressOf(post);
        return posted.Length > 0 ? RefineByMap(posted, MapPlacesOf(Wp.Content(post))) : "";
    }

    static string PostedAddressOf(JsonElement post)
    {
        var s = Sections(Wp.Content(post));
        var body = s.GetValueOrDefault("物件概要") ?? "";
        var shozai = Shozai().Match(body) is { Success: true } m ? m.Groups[1].Value
            : s.TryGetValue("住所", out var address) ? address.Split('\n')[0] : "";

        // タイトルの【】にも所在地が入っている (本文に都道府県が無いことがある)
        var inTitle = Bracket().Match(Html.StripTags(Wp.Title(post))) is { Success: true } t ? t.Groups[1].Value : "";

        var primary = Text.SplitAddress(shozai);
        var fallback = Text.SplitAddress(inTitle);

        var prefecture = Or(primary.Prefecture, fallback.Prefecture);
        // 掲示板には物件ではないカテゴリ案内の記事も混ざる。住所が取れないものは対象外
        if (prefecture.Length == 0) return "";

        var city = Or(primary.City, fallback.City);
        var rest = Or(primary.Prefecture.Length > 0 ? primary.Rest : shozai, fallback.Rest);
        return Text.NormalizeAddress(prefecture, city, LeadingComma().Replace(rest, ""));
    }

    static string Or(string a, string b) => a.Length > 0 ? a : b;

    static string PropertyType(Dictionary<string, string> s, string title)
    {
        var building = s.GetValueOrDefault("建物の有無") ?? "";
        if (building.Contains("建物なし", StringComparison.Ordinal)) return "土地のみ";
        if (building.Contains("建物あり", StringComparison.Ordinal)) return "土地・建物";
        if (BuildingWords().IsMatch(title)) return "土地・建物";
        if (LandWords().IsMatch(title)) return "土地のみ";
        return "その他";
    }

    public override IEnumerable<string> AddressesOf(Context c) =>
        // 掲載側が座標を持たないので全件を住所から引く
        c.ReadRaw(Name).Select(AddressOf);

    public override Converted ToMapProperties(Context c, IReadOnlyDictionary<string, GeoHit?> geo)
    {
        var properties = new List<MapProperty>();
        var unmapped = 0;

        foreach (var post in c.ReadRaw(Name))
        {
            var address = AddressOf(post);
            if ((address.Length > 0 ? geo.GetValueOrDefault(address) : null) is not { } hit)
            {
                unmapped++;
                continue;
            }

            var s = Sections(Wp.Content(post));
            var title = Html.StripTags(Wp.Title(post));
            var categories = post.At("categories") is { ValueKind: JsonValueKind.Array } cats
                ? cats.EnumerateArray().Select(x => x.Number()).ToList()
                : [];
            var known = categories.FirstOrDefault(id => Categories.Any(cat => cat.Id == id), 0);
            var status = Categories.FirstOrDefault(cat => cat.Id == known).Status ?? "募集中";
            var split = Text.SplitAddress(address);

            properties.Add(new MapProperty
            {
                Id = $"md:{post.Str("id")}",
                Source = Name,
                Url = post.Str("link") ?? "",
                Title = title,
                Status = status,
                Type = PropertyType(s, title),
                Prefecture = split.Prefecture,
                City = split.City,
                Address = split.Rest,
                Lat = hit.Lat,
                Lng = hit.Lng,
                // 掲示板は 0 円譲渡が前提。読めなければ 0 円として扱う
                Price = Text.ParsePrice(s.GetValueOrDefault("譲渡代金") ?? s.GetValueOrDefault("取引金額") ?? s.GetValueOrDefault("譲渡条件") ?? "", 0),
                PublishedAt = Text.JstToIso(post.Str("date") ?? ""),
                Image = Wp.Image(post),
                Approx = hit.Title,
            });
        }

        return new(properties, unmapped);
    }

    [GeneratedRegex("[?&;]pb=([^\"&]+)")]
    private static partial Regex Pb();

    [GeneratedRegex("!2z([^!]+)")]
    private static partial Regex PlaceName();

    [GeneratedRegex("!1z([^!]+)")]
    private static partial Regex SearchWords();

    [GeneratedRegex("^おおよその位置（(.+?)付近）$")]
    private static partial Regex Approximate();

    [GeneratedRegex("^〒?" + Js.Space + "*[0-9]{3}-?[0-9]{4}" + Js.Space + "*")]
    private static partial Regex PostalCode();

    [GeneratedRegex("[0-9０-９]|番地")]
    private static partial Regex Banchi();

    [GeneratedRegex("所在[：:]" + Js.Space + "*([^\\n\\r\\u2028\\u2029]+)")]
    private static partial Regex Shozai();

    [GeneratedRegex("【(.+?)】")]
    private static partial Regex Bracket();

    [GeneratedRegex("^[、,]")]
    private static partial Regex LeadingComma();

    [GeneratedRegex("古民家|空き家|建物")]
    private static partial Regex BuildingWords();

    [GeneratedRegex("土地|山林|農地|田畑|原野|宅地")]
    private static partial Regex LandWords();
}
