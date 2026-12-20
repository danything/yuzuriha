using Yuzuriha.Collect.Sources;

namespace Yuzuriha.Collect;

/// <summary>
/// 取得 → 住所検索 → map.json の生成。CronJob から同じ実行ファイルの引数で呼ぶ (<see cref="Cli"/>)。
/// 取得元ごとの言い方の違い (ステータス・地方) は、ここで揃えてから地図に渡す
/// </summary>
public sealed class Builder(Context context, Geocoder geocoder)
{
    /// <summary>取得元の一覧。ここに 1 つ足せば、取得・住所検索・map.json への合流すべてに乗る</summary>
    public static readonly IReadOnlyList<Source> Sources =
        [new FieldMatching(), new Makedosan(), new Nisumel(), new Ieichiba(), new Zenkoku()];

    public const string MapName = "map.json";

    /// <summary>
    /// 同じ状態を指すのに言い方が違うものがあるので、揃えてから地図に出す。
    /// フィールドマッチングの「公開中」は他サイトの「募集中」、同じく「交渉中」は負動産の掲示板の「商談中」にあたる
    /// </summary>
    static readonly Dictionary<string, string> StatusAliases = new(StringComparer.Ordinal)
    {
        ["公開中"] = "募集中",
        ["交渉中"] = "商談中",
    };

    /// <summary>
    /// 地方は都道府県から引く。zero.estate だけが自前で持っているが、同じ県に「中部」と「東海」が混ざるなど
    /// 揺れているので、掲載側の値は使わない。並びは北から南 (地図の地方の並び)
    /// </summary>
    static readonly (string Region, string Prefectures)[] Regions =
    [
        ("北海道", "北海道"),
        ("東北", "青森 岩手 宮城 秋田 山形 福島"),
        ("関東", "茨城 栃木 群馬 埼玉 千葉 東京 神奈川"),
        ("甲信越", "新潟 山梨 長野"),
        ("北陸", "富山 石川 福井"),
        ("東海", "岐阜 静岡 愛知 三重"),
        ("近畿", "滋賀 京都 大阪 兵庫 奈良 和歌山"),
        ("中国", "鳥取 島根 岡山 広島 山口"),
        ("四国", "徳島 香川 愛媛 高知"),
        ("九州・沖縄", "福岡 佐賀 長崎 熊本 大分 宮崎 鹿児島 沖縄"),
    ];

    static readonly Dictionary<string, string> RegionOf = Regions
        .SelectMany(r => r.Prefectures.Split(' ').Select(p => (p, r.Region)))
        .ToDictionary(x => x.p, x => x.Region, StringComparer.Ordinal);

    /// <summary>掲載側は「東京都」「鹿児島県」の形。北海道だけは接尾辞を落とせない</summary>
    public static string RegionOfPrefecture(string prefecture) =>
        RegionOf.GetValueOrDefault(prefecture)
        ?? (prefecture.Length > 0 && prefecture[^1] is '都' or '府' or '県' ? RegionOf.GetValueOrDefault(prefecture[..^1]) : null)
        ?? "";

    /// <summary>取得元ごとの生データを 1 つの map.json にまとめる</summary>
    public void GenerateJson(DateTimeOffset now)
    {
        var geo = geocoder.LoadCache();
        var properties = new List<MapProperty>();
        var sources = new List<(Source Source, int Count)>();
        int unmapped = 0, filtered = 0;

        foreach (var source in Sources)
        {
            var result = source.ToMapProperties(context, geo);
            properties.AddRange(result.Properties.Select(p => p with
            {
                Status = StatusAliases.GetValueOrDefault(p.Status) ?? p.Status,
                Region = RegionOfPrefecture(p.Prefecture),
            }));
            unmapped += result.Unmapped;
            filtered += result.Filtered;
            if (result.Properties.Count > 0) sources.Add((source, result.Properties.Count));
        }

        // 新しい順。同じ日時は取得元の並びのまま
        properties = [.. properties.OrderByDescending(p => p.PublishedAt, StringComparer.Ordinal)];

        Json.WriteFile(Path.Combine(context.DataDir, MapName), w =>
        {
            w.WriteStartObject();
            w.WriteString("generatedAt", Js.IsoString(now));
            w.WriteNumber("total", properties.Count);
            w.WriteNumber("unmapped", unmapped);
            // 五十音順に並べると北から南の並びが崩れるので、地方は順番も渡す
            w.WriteStartArray("regions");
            foreach (var (region, _) in Regions)
                if (properties.Any(p => p.Region == region)) w.WriteStringValue(region);
            w.WriteEndArray();
            w.WriteStartArray("sources");
            foreach (var (source, count) in sources)
            {
                w.WriteStartObject();
                w.WriteString("name", source.Name);
                w.WriteString("label", source.Label);
                w.WriteString("url", source.Url);
                w.WriteNumber("count", count);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("properties");
            foreach (var p in properties) Write(w, p);
            w.WriteEndArray();
            w.WriteEndObject();
        }, Json.Compact);

        var approx = properties.Count(p => p.Approx is not null);
        context.Log.WriteLine(
            $"data/{MapName} 出力完了 ({properties.Count} 件 / うち住所から推定 {approx} 件 / " +
            $"座標なし {unmapped} 件{(filtered > 0 ? $" / 価格で除外 {filtered} 件" : "")})");
        foreach (var (source, count) in sources) context.Log.WriteLine($"  {source.Label}: {count} 件");
    }

    static void Write(System.Text.Json.Utf8JsonWriter w, MapProperty p)
    {
        w.WriteStartObject();
        w.WriteString("id", p.Id);
        w.WriteString("source", p.Source);
        w.WriteString("url", p.Url);
        w.WriteString("title", p.Title);
        w.WriteString("status", p.Status);
        w.WriteString("type", p.Type);
        w.WriteString("prefecture", p.Prefecture);
        w.WriteString("city", p.City);
        w.WriteString("address", p.Address);
        w.WriteJsNumber("lat", p.Lat);
        w.WriteJsNumber("lng", p.Lng);
        w.WriteJsNumber("price", p.Price);
        w.WriteString("builtYear", p.BuiltYear);
        w.WriteJsNumber("views", p.Views);
        w.WriteJsNumber("favorites", p.Favorites);
        w.WriteStartArray("notes");
        foreach (var note in p.Notes) w.WriteStringValue(note);
        w.WriteEndArray();
        w.WriteString("publishedAt", p.PublishedAt);
        w.WriteString("image", p.Image);
        w.WriteString("approx", p.Approx);
        w.WriteString("region", p.Region);
        w.WriteEndObject();
    }

    /// <summary>座標を持たない物件の住所をまとめて引く</summary>
    public Task RunGeocode() => geocoder.GeocodeMissing(Sources.SelectMany(s => s.AddressesOf(context)).ToList());

    /// <summary>取得できない取得元があっても、残りで地図は作れるようにする。<paramref name="only"/> を渡すとその取得元だけを取る</summary>
    public async Task FetchAll(IReadOnlyCollection<string>? only = null)
    {
        foreach (var source in Sources.Where(s => only is null || only.Contains(s.Command)))
        {
            try
            {
                await source.Fetch(context);
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException or FormatException or InvalidOperationException or IOException)
            {
                context.Log.WriteLine($"{source.Label}: {e.Message}");
            }
        }
    }

    /// <summary>取得から生成まで通しで実行する</summary>
    public async Task RunBuild(DateTimeOffset now)
    {
        await FetchAll();
        await RunGeocode();
        GenerateJson(now);
    }
}
