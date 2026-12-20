using System.IO.Compression;
using System.Text;
using Microsoft.Net.Http.Headers;

namespace Yuzuriha;

/// <summary>
/// 地図の配信。配るのはページと map.json と assets/ の中身だけ。
/// 要求されたパスからファイル名を組み立てると <c>..</c> でほかを読まれるので、起動時に作った一覧と照合して、
/// 載っていないものは 404 にする。
///
/// 圧縮はここで行う (前段の Gateway API に圧縮のフィルタが無い)。zstd と gzip。
/// </summary>
public sealed class Site(Resource page, IReadOnlyDictionary<string, Resource> assets, MapData map)
{
    /// <summary>掲載元の検索流入を奪わない約束をしているので、明示しておく</summary>
    const string RobotsTag = "noindex, nofollow";

    public async Task Serve(HttpContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        var path = req.Path.Value ?? "/";

        // 死活。中身は読まない (map.json がまだ無くても配信はできる)
        if (path == "/healthz")
        {
            res.ContentType = "text/plain;charset=utf-8";
            await res.WriteAsync("ok");
            return;
        }

        var cache = Versioning.Revalidate;
        Resource? resource;
        if (path is "/" or "/index.html") resource = page;
        else if (path == "/map.json") resource = map.Current();
        else if (path.StartsWith("/assets/", StringComparison.Ordinal) && assets.TryGetValue(path["/assets/".Length..], out resource))
            cache = Versioning.AssetCacheControl(req.Query["v"].FirstOrDefault(), resource.Version);
        else resource = null;

        if (resource is null)
        {
            res.StatusCode = StatusCodes.Status404NotFound;
            res.ContentType = "text/plain;charset=utf-8";
            await res.WriteAsync("Not Found");
            return;
        }

        var etag = $"W/\"{resource.Version}\"";
        res.Headers.CacheControl = cache;
        res.Headers.ETag = etag;
        res.Headers["x-robots-tag"] = RobotsTag;

        if (req.Headers.IfNoneMatch == etag)
        {
            res.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        res.ContentType = resource.Type;
        var body = resource.Body;
        // 圧縮が効くのはテキストだけ。画像は既に圧縮済みなので触らない。小さいものは伸ばすだけ無駄なので閾値を置く
        if (resource.Compressible)
        {
            // 同じ URL でも Accept-Encoding で中身が変わるので、キャッシュに知らせる
            res.Headers.Vary = HeaderNames.AcceptEncoding;
            var accept = req.Headers.AcceptEncoding.ToString();
            if (accept.Contains("zstd", StringComparison.Ordinal))
            {
                res.Headers.ContentEncoding = "zstd";
                body = resource.Zstd;
            }
            else if (accept.Contains("gzip", StringComparison.Ordinal))
            {
                res.Headers.ContentEncoding = "gzip";
                body = resource.Gzip;
            }
        }
        res.ContentLength = body.Length;
        if (HttpMethods.IsHead(req.Method)) return;
        await res.Body.WriteAsync(body);
    }
}

/// <summary>配る 1 つのもの。版は中身から作る (URL と ETag)。圧縮したものは初めて要るときに作って持つ</summary>
public sealed class Resource
{
    readonly Lazy<byte[]> zstd;
    readonly Lazy<byte[]> gzip;

    public Resource(byte[] body, string type)
    {
        Body = body;
        Type = type;
        Version = Versioning.Digest(body);
        Compressible = body.Length >= 1024 && IsText(type);
        zstd = new(() => Compress(body, s => new ZstandardStream(s, CompressionMode.Compress)));
        gzip = new(() => Compress(body, s => new GZipStream(s, CompressionLevel.Optimal)));
    }

    public byte[] Body { get; }
    public string Type { get; }
    public string Version { get; }
    public bool Compressible { get; }
    public byte[] Zstd => zstd.Value;
    public byte[] Gzip => gzip.Value;

    static bool IsText(string type) =>
        type.StartsWith("text/", StringComparison.Ordinal)
        || type.StartsWith("image/svg+xml", StringComparison.Ordinal)
        || type.StartsWith("application/json", StringComparison.Ordinal)
        || type.StartsWith("application/javascript", StringComparison.Ordinal)
        || type.StartsWith("application/xml", StringComparison.Ordinal)
        || type.StartsWith("application/manifest+json", StringComparison.Ordinal);

    static byte[] Compress(byte[] body, Func<Stream, Stream> open)
    {
        using var output = new MemoryStream();
        using (var stream = open(output)) stream.Write(body);
        return output.ToArray();
    }

    /// <summary>拡張子から。Bun が付けていたのと同じ値</summary>
    public static string TypeOf(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".html" => "text/html;charset=utf-8",
        ".json" => "application/json;charset=utf-8",
        ".js" or ".mjs" => "text/javascript;charset=utf-8",
        ".css" => "text/css;charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".ico" => "image/x-icon",
        ".txt" => "text/plain;charset=utf-8",
        _ => "application/octet-stream",
    };

    public static Resource Text(string text, string type) => new(Encoding.UTF8.GetBytes(text), type);
}

/// <summary>
/// data/map.json。1 日 1 回しか変わらないので、TTL で当てずに毎回問い合わせさせて 304 を返す。
/// 読み直すのは大きさか更新時刻が変わったときだけ (取得は別のプロセスが書く)
/// </summary>
public sealed class MapData(string path)
{
    sealed record Snapshot(long Size, DateTime Modified, Resource Resource);

    /// <summary>要求は並んで来るので、組を丸ごと 1 つの参照で差し替える (読みかけに半分だけ替わった組を見せない)</summary>
    Snapshot? current;

    public Resource? Current()
    {
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        var known = current;
        if (known is { } k && k.Size == info.Length && k.Modified == info.LastWriteTimeUtc) return k.Resource;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return null; }
        var resource = new Resource(bytes, Resource.TypeOf(path));
        current = new Snapshot(info.Length, info.LastWriteTimeUtc, resource);
        return resource;
    }
}
