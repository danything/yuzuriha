using System.Text.Json;

namespace Yuzuriha.Collect;

/// <summary>地図が読む共通の物件。取得元ごとの差はここに吸収する。並びは map.json の項目の並び (Bun 版と同じ)</summary>
public sealed record MapProperty
{
    /// <summary>取得元をまたいで一意にするため "fm:960160" のように前置する</summary>
    public required string Id { get; init; }
    public required string Source { get; init; }
    public required string Url { get; init; }
    public required string Title { get; init; }
    public required string Status { get; init; }
    public required string Type { get; init; }
    public required string Prefecture { get; init; }
    public required string City { get; init; }
    public required string Address { get; init; }
    public required double Lat { get; init; }
    public required double Lng { get; init; }
    /// <summary>円。0 円前提のサイトでも 1 円掲載などがあるので数値で持つ</summary>
    public required double Price { get; init; }
    public string? BuiltYear { get; init; }
    public double Views { get; init; }
    public double Favorites { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
    public required string PublishedAt { get; init; }
    /// <summary>掲載元の画像。無ければ null</summary>
    public string? Image { get; init; }
    /// <summary>座標を住所から推定した場合、一致した住所。掲載元の座標を使ったときは null</summary>
    public string? Approx { get; init; }
    /// <summary>地方。どの取得元も持っていない (持っていても揺れている) ので、都道府県から Builder が埋める</summary>
    public string Region { get; init; } = "";
}

public sealed record Converted(List<MapProperty> Properties, int Unmapped, int Filtered = 0);

/// <summary>
/// 取得元。1 つ足せば、取得・住所検索・map.json への合流すべてに乗る (<see cref="Sources.All"/> に並べる)。
/// 生データは取得元ごとの形のまま data/&lt;Name&gt;.json に置く
/// </summary>
public abstract class Source
{
    /// <summary>map.json に入る識別子。生データのファイル名にも使う</summary>
    public abstract string Name { get; }
    public abstract string Label { get; }
    public abstract string Url { get; }
    /// <summary><c>yuzuriha fetch &lt;Command&gt;</c> で呼ぶときの名前</summary>
    public abstract string Command { get; }

    public abstract Task Fetch(Context context);

    /// <summary>座標を持たない物件のために住所検索へ渡す住所。空文字は対象外</summary>
    public abstract IEnumerable<string> AddressesOf(Context context);

    public abstract Converted ToMapProperties(Context context, IReadOnlyDictionary<string, GeoHit?> geo);
}

/// <summary>取得と生成に要るもの (問い合わせ・置き場・設定・ログ)</summary>
public sealed record Context(Fetcher Fetcher, string DataDir, Limits Limits, TextWriter Log)
{
    public string RawFile(string name) => Path.Combine(DataDir, $"{name}.json");

    /// <summary>JSON のまま持つ生データ (WordPress の投稿・フィールドマッチングの物件)</summary>
    public List<JsonElement> ReadRaw(string name) =>
        File.Exists(RawFile(name)) ? Json.ReadList(File.ReadAllText(RawFile(name))) : [];

    public void SaveRaw(string name, IReadOnlyCollection<JsonElement> items)
    {
        Json.WriteFile(RawFile(name), w =>
        {
            w.WriteStartArray();
            foreach (var item in items) item.WriteTo(w);
            w.WriteEndArray();
        }, Json.Pretty);
        Log.WriteLine($"data/{name}.json 保存完了 ({items.Count} 件)");
    }

    public List<T> ReadRaw<T>(string name, System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<T>> type) =>
        File.Exists(RawFile(name)) ? JsonSerializer.Deserialize(File.ReadAllText(RawFile(name)), type) ?? [] : [];

    public void SaveRaw<T>(string name, List<T> items, System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<T>> type)
    {
        Json.WriteFile(RawFile(name), w => JsonSerializer.Serialize(w, items, type), Json.Pretty);
        Log.WriteLine($"data/{name}.json 保存完了 ({items.Count} 件)");
    }
}

/// <summary>地図に載せる価格の上限 (円) と間隔。環境変数で替えられる (README の「環境変数」)</summary>
public sealed record Limits(double FmMaxPrice = 1, double IeMaxPrice = 0)
{
    public static Limits FromEnvironment(Func<string, string?> env) => new(
        Number(env("FM_MAX_PRICE"), 1),
        Number(env("IE_MAX_PRICE"), 0));

    /// <summary><c>Number(Bun.env.X ?? 既定)</c></summary>
    public static double Number(string? value, double fallback) => value is null ? fallback : Js.Number(value);
}
