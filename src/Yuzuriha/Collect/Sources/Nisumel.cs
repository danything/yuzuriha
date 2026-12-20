using System.Text.Json;
using System.Text.RegularExpressions;

namespace Yuzuriha.Collect.Sources;

/// <summary>
/// NISUMEL ニスメル (株式会社いち・エステート) から物件を取得する。
///
/// WordPress の REST API が開いている。物件はカテゴリ 23〜25 (住居・土地・農地山林) の投稿で、
/// 本文の「物件概要」が &lt;table&gt; の見出しセル 2 列 (項目・値) になっている。座標は無いので住所から引く。
/// </summary>
public sealed partial class Nisumel : Source
{
    const string Base = "https://ichi-estate.com";

    /// <summary>《住居・建物》《土地・宅地》《農地・山林》。地域カテゴリや読み物は含めない</summary>
    const string Categories = "23,24,25";

    public override string Name => "nisumel";
    public override string Label => "NISUMEL";
    public override string Url => "https://ichi-estate.com/";
    public override string Command => "ni";

    public override async Task Fetch(Context c)
    {
        var (posts, _) = await c.Fetcher.WpPosts(Base, [("categories", Categories)], "NISUMEL");
        c.SaveRaw(Name, posts);
    }

    /// <summary>物件概要のテーブルは &lt;tr&gt; に「項目セル・値セル」が並んでいる</summary>
    static Dictionary<string, string> Summary(string html)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in Html.Parse(html).QuerySelectorAll("tr"))
        {
            var cells = row.Children.Where(e => e.LocalName is "th" or "td").Select(e => Html.TextOf(e)).ToList();
            if (cells.Count >= 2 && cells[0].Length > 0) map[cells[0]] = cells[1];
        }
        return map;
    }

    /// <summary>タイトルは「15. 静岡県 熱海市｜熱海の別荘地 526㎡の土地が0円」の形</summary>
    static (string Title, string Prefecture, string City) TitleParts(string rendered)
    {
        var title = Html.StripTags(rendered);
        var head = Number().Replace(Bar().Split(title)[0], "");
        var a = Text.SplitAddress(head);
        return (title, a.Prefecture, a.City);
    }

    static bool IsSample(JsonElement post) => Wp.Title(post).Contains("サンプル", StringComparison.Ordinal);

    public static string AddressOf(JsonElement post)
    {
        var (_, prefecture, city) = TitleParts(Wp.Title(post));
        if (prefecture.Length == 0) return "";
        return Text.NormalizeAddress(prefecture, city, Summary(Wp.Content(post)).GetValueOrDefault("所在地") ?? "");
    }

    public override IEnumerable<string> AddressesOf(Context c) =>
        c.ReadRaw(Name).Where(post => !IsSample(post)).Select(AddressOf);

    public override Converted ToMapProperties(Context c, IReadOnlyDictionary<string, GeoHit?> geo)
    {
        var properties = new List<MapProperty>();
        var unmapped = 0;

        foreach (var post in c.ReadRaw(Name))
        {
            // 「愛知｜空家 サンプル」などの見本投稿は物件ではない
            if (IsSample(post)) continue;

            var address = AddressOf(post);
            if ((address.Length > 0 ? geo.GetValueOrDefault(address) : null) is not { } hit)
            {
                unmapped++;
                continue;
            }

            var table = Summary(Wp.Content(post));
            var (title, prefecture, city) = TitleParts(Wp.Title(post));
            var category = table.GetValueOrDefault("分類") ?? "";

            properties.Add(new MapProperty
            {
                Id = $"ni:{post.Str("id")}",
                Source = Name,
                Url = post.Str("link") ?? "",
                Title = title,
                // 掲載が続いている間は募集中として扱う (成約済みは取り下げられる)
                Status = "募集中",
                Type = category.Contains("建物", StringComparison.Ordinal) ? "土地・建物"
                    : category.Contains("土地", StringComparison.Ordinal) ? "土地のみ"
                    : category,
                Prefecture = prefecture,
                City = city,
                Address = table.GetValueOrDefault("所在地") ?? "",
                Lat = hit.Lat,
                Lng = hit.Lng,
                Price = Text.ParsePrice(table.GetValueOrDefault("価格") ?? "", 0),
                Notes = [.. new[] { table.GetValueOrDefault("現況"), table.GetValueOrDefault("地目") }
                    .OfType<string>().Where(n => n.Length > 0 && n != "-")],
                PublishedAt = Text.JstToIso(post.Str("date") ?? ""),
                Image = Wp.Image(post),
                Approx = hit.Title,
            });
        }

        return new(properties, unmapped);
    }

    [GeneratedRegex("[｜|]")]
    private static partial Regex Bar();

    [GeneratedRegex("^" + Js.Space + @"*[0-9]+\." + Js.Space + "*")]
    private static partial Regex Number();
}
