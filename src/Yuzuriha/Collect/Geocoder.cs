using System.Text.Json;

namespace Yuzuriha.Collect;

/// <summary>住所検索で一致した場所。<see cref="Title"/> は API が実際に一致させた住所 (どこまで絞れたか分かるように残す)</summary>
public sealed record GeoHit(double Lat, double Lng, string Title);

/// <summary>
/// 座標を持たない物件を住所から推定する。
///
/// 国土地理院の住所検索 API (地理院地図が使っているもの) を叩く。キーは不要。
/// 結果は geocode-cache.json に貯めて、次回以降は問い合わせない (外れた住所も null として覚える)
/// </summary>
public sealed class Geocoder(Fetcher fetcher, string dataDir, TimeSpan delay, TextWriter log)
{
    const string Endpoint = "https://msearch.gsi.go.jp/address-search/AddressSearch";
    public const string CacheName = "geocode-cache.json";

    string CacheFile => Path.Combine(dataDir, CacheName);

    /// <summary>住所 → 一致 (null は引いたが無かったもの)。並びは引いた順 (Bun 版のファイルと同じ)</summary>
    public Dictionary<string, GeoHit?> LoadCache()
    {
        var cache = new Dictionary<string, GeoHit?>(StringComparer.Ordinal);
        if (!File.Exists(CacheFile)) return cache;
        using var doc = JsonDocument.Parse(File.ReadAllText(CacheFile));
        foreach (var entry in doc.RootElement.EnumerateObject())
        {
            var v = entry.Value;
            cache[entry.Name] = v.ValueKind == JsonValueKind.Object
                ? new GeoHit(v.Number("lat"), v.Number("lng"), v.Str("title") ?? "")
                : null;
        }
        return cache;
    }

    void SaveCache(Dictionary<string, GeoHit?> cache) => Json.WriteFile(CacheFile, w =>
    {
        w.WriteStartObject();
        foreach (var (query, hit) in cache)
        {
            if (hit is null)
            {
                w.WriteNull(query);
                continue;
            }
            w.WriteStartObject(query);
            w.WriteJsNumber("lat", hit.Lat);
            w.WriteJsNumber("lng", hit.Lng);
            w.WriteString("title", hit.Title);
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }, Json.Pretty);

    async Task<GeoHit?> Search(string query)
    {
        using var res = await fetcher.Send(HttpMethod.Get, $"{Endpoint}?q={Js.EncodeUriComponent(query)}", "application/json");
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"住所検索: HTTP {(int)res.StatusCode} ({query})");
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0) return null;
        var best = doc.RootElement[0];
        if (best.At("geometry", "coordinates") is not { ValueKind: JsonValueKind.Array } coords || coords.GetArrayLength() < 2) return null;
        return new GeoHit(coords[1].GetDouble(), coords[0].GetDouble(), best.Str("properties", "title") ?? query);
    }

    /// <summary>まだ引いていない住所だけ問い合わせ、キャッシュを更新して返す</summary>
    public async Task<Dictionary<string, GeoHit?>> GeocodeMissing(IEnumerable<string> queries)
    {
        var cache = LoadCache();
        var todo = queries.Distinct(StringComparer.Ordinal).Where(q => q.Length > 0 && !cache.ContainsKey(q)).ToList();
        if (todo.Count == 0)
        {
            log.WriteLine("住所検索: 新しく引く住所はありません");
            return cache;
        }

        log.WriteLine($"住所検索: {todo.Count} 件を問い合わせます");
        var found = 0;
        // 途中で止まっても (CronJob の打ち切りなど)、そこまでに引いた分は残す
        try
        {
            for (var i = 0; i < todo.Count; i++)
            {
                var query = todo[i];
                try
                {
                    var hit = await Search(query);
                    cache[query] = hit;
                    if (hit is not null) found++;
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException)
                {
                    // 失敗は覚えさせない。次回また引けばいい
                    log.WriteLine($"  {query}: {e.Message}");
                }
                if ((i + 1) % 20 == 0) log.WriteLine($"  {i + 1}/{todo.Count}");
                await Fetcher.Sleep(delay);
            }
        }
        finally
        {
            SaveCache(cache);
        }
        log.WriteLine($"data/{CacheName} 保存完了 (今回 {found}/{todo.Count} 件ヒット)");
        return cache;
    }
}
