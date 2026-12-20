using System.Text.Json;

namespace Yuzuriha.Collect.Sources;

/// <summary>
/// フィールドマッチング (株式会社KLC) から物件を取得する。
///
/// 検索は POST /api/property/search?page=N で、本文に {page, sort} が要る (sort は必須)。
/// 1 ページ 10 件で固定。per_page 等を渡しても無視される。ログインは不要。
///
/// 並び順にタイブレークが無いらしく、ページをまたぐと同じ物件が重複して出たり、
/// 逆に一度も出てこない物件があったりする (全ページ舐めても 973 件中 783 件しか取れない)。
/// そこで都道府県で区切り、区切りごとに件数が揃うまで並び順を変えて重ねる。
/// </summary>
public sealed class FieldMatching : Source
{
    const string Base = "https://fieldmatching.klc1809.com";
    const string Search = $"{Base}/api/property/search";

    /// <summary>取りこぼしを埋めるために試す並び順</summary>
    static readonly int[] Sorts = [1, 2, 3, 4];

    public override string Name => "fieldmatching";
    public override string Label => "フィールドマッチング";
    public override string Url => "https://fieldmatching.klc1809.com/";
    public override string Command => "fm";

    static async Task<JsonElement> SearchPage(Context c, int page, int sort, string prefecture, int attempt = 0)
    {
        // sort が「選別フィールド」。省くと 400 になる
        var body = $$"""{"page":{{page}},"sort":{{sort}},"prefecture_id":["{{prefecture}}"]}""";
        using var res = await c.Fetcher.Send(HttpMethod.Post, $"{Search}?page={page}", "application/json, text/plain, */*", body);
        var status = (int)res.StatusCode;
        // 混み合っているときは間隔を空けて数回だけ待つ
        if ((status == 429 || status >= 500) && attempt < 3)
        {
            await Fetcher.Sleep(c.Fetcher.Delay * Math.Pow(2, attempt + 1));
            return await SearchPage(c, page, sort, prefecture, attempt + 1);
        }
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"フィールドマッチング {page}ページ目: HTTP {status}");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    public override async Task Fetch(Context c)
    {
        var found = new Dictionary<double, JsonElement>();
        var requests = 0;
        var expected = 0d;

        for (var prefecture = 1; prefecture <= 47; prefecture++)
        {
            var pref = prefecture.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var seen = new HashSet<double>();
            var total = 0d;

            foreach (var sort in Sorts)
            {
                var first = await SearchPage(c, 1, sort, pref);
                requests++;
                if (first.At("data") is not { } data) break;

                total = data.Number("total");
                void Collect(JsonElement page)
                {
                    if (page.At("data") is not { ValueKind: JsonValueKind.Array } items) return;
                    foreach (var item in items.EnumerateArray())
                    {
                        var id = item.Number("id");
                        seen.Add(id);
                        found[id] = item;
                    }
                }
                Collect(data);

                var last = data.Number("last_page");
                for (var page = 2; page <= last; page++)
                {
                    await c.Fetcher.Sleep();
                    var res = await SearchPage(c, page, sort, pref);
                    requests++;
                    if (res.At("data") is not { } next) break;
                    Collect(next);
                }

                // 件数が揃ったら並び順を変える必要はない
                if (seen.Count >= total) break;
                await c.Fetcher.Sleep();
            }

            expected += total;
            if (total > 0 && seen.Count < total)
                c.Log.WriteLine($"  都道府県 {pref}: {seen.Count}/{total} 件しか取れませんでした");
            await c.Fetcher.Sleep();
        }

        c.Log.WriteLine($"フィールドマッチング: {found.Count}/{expected} 件 (リクエスト {requests} 回)");
        c.SaveRaw(Name, found.Values);
    }

    /// <summary>詳細ページの URL は id を 5 桁ゼロ埋めして a を付けたもの</summary>
    static string DetailUrl(JsonElement item) => $"{Base}/property/a{(item.Str("id") ?? "").PadLeft(5, '0')}";

    static string Join(JsonElement item) =>
        string.Concat(new[] { item.Str("block"), item.Str("address") }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>掲載側に座標が無いとき、住所検索の結果で補う</summary>
    static string AddressOf(JsonElement item) =>
        Text.NormalizeAddress(item.Str("prefectures_name") ?? "", item.Str("city") ?? "", Join(item));

    static double Coord(JsonElement item, string key) => Text.ToNumber(item.Str(key));

    public override IEnumerable<string> AddressesOf(Context c) =>
        c.ReadRaw(Name)
            .Where(item => !Truthy(item, "lat") || !Truthy(item, "lng"))
            .Select(AddressOf);

    /// <summary>JavaScript の真偽 (null・空文字・0 は偽)</summary>
    static bool Truthy(JsonElement item, string key) => item.At(key) is { } v && v.ValueKind switch
    {
        JsonValueKind.String => v.GetString()!.Length > 0,
        JsonValueKind.Number => v.GetDouble() is var d && d != 0 && !double.IsNaN(d),
        JsonValueKind.False => false,
        _ => true,
    };

    public override Converted ToMapProperties(Context c, IReadOnlyDictionary<string, GeoHit?> geo)
    {
        var properties = new List<MapProperty>();
        int unmapped = 0, filtered = 0;

        foreach (var item in c.ReadRaw(Name))
        {
            var price = Text.ToNumber(item.Str("sale_price"));
            if (!double.IsFinite(price) || price > c.Limits.FmMaxPrice)
            {
                filtered++;
                continue;
            }

            var lat = Coord(item, "lat");
            var lng = Coord(item, "lng");
            string? approx = null;
            if (!double.IsFinite(lat) || !double.IsFinite(lng))
            {
                if (geo.GetValueOrDefault(AddressOf(item)) is not { } hit)
                {
                    unmapped++;
                    continue;
                }
                (lat, lng, approx) = (hit.Lat, hit.Lng, hit.Title);
            }

            // 建物の有無は is_building、築年は不明だと -1 が入る
            var year = item.Number("construction_year");
            var builtYear = item.At("construction_year") is not null && year > 0 ? $"{item.Str("construction_year")}年" : null;
            var registered = item.Str("registered_at");

            properties.Add(new MapProperty
            {
                Id = $"fm:{item.Str("id")}",
                Source = Name,
                Url = DetailUrl(item),
                Title = item.Str("name") ?? "",
                Status = item.Str("status_title") ?? "",
                Type = item.Str("ground_name") ?? "",
                Prefecture = item.Str("prefectures_name") ?? "",
                City = item.Str("city") ?? "",
                Address = Join(item),
                Lat = lat,
                Lng = lng,
                Price = price,
                BuiltYear = builtYear,
                Favorites = item.Number("sum_liked") is var liked && double.IsFinite(liked) && liked != 0 ? liked : 0,
                Notes = item.At("categories") is { ValueKind: JsonValueKind.Array } cats
                    ? [.. cats.EnumerateArray().Select(cat => cat.Str("name") ?? "")]
                    : [],
                // registered_at は JST の "YYYY-MM-DD HH:mm:ss"
                PublishedAt = !string.IsNullOrEmpty(registered) ? Text.JstToIso(registered) : item.Str("created_at") ?? "",
                Image = item.Str("image_url"),
                Approx = approx,
            });
        }

        return new(properties, unmapped, filtered);
    }
}
