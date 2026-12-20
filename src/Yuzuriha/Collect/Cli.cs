namespace Yuzuriha.Collect;

/// <summary>
/// 0 円物件を各サイトから集めて、地図が読む map.json を作るサブコマンド。
/// 配信と同じ実行ファイルで、CronJob から引数を付けて動かす (<c>yuzuriha build</c>)
/// </summary>
public static class Cli
{
    public static readonly string[] Commands = ["build", "fetch", "geocode", "json"];

    public static async Task<int> Run(string[] args, Func<string, string?> env, TextWriter log, HttpMessageHandler? handler = null, string? dataDir = null)
    {
        SocketsHttpHandler? own;
        try { own = handler is null ? Fetcher.CreateHandler(env("HTTPS_PROXY") is { Length: > 0 } proxy ? proxy : env("https_proxy")) : null; }
        catch (ArgumentException e)
        {
            log.WriteLine(e.Message);
            return 2;
        }
        using var http = Fetcher.CreateClient(handler ?? own);
        var fetcher = new Fetcher(http, Delay(env("FETCH_DELAY_MS"), 700));
        var dir = dataDir ?? Path.Combine(Directory.GetCurrentDirectory(), "data");
        var context = new Context(fetcher, dir, Limits.FromEnvironment(env), log);
        var builder = new Builder(context, new Geocoder(fetcher, dir, Delay(env("GEOCODE_DELAY_MS"), 500), log));

        switch (args)
        {
            case ["build"]:
                await builder.RunBuild(DateTimeOffset.UtcNow);
                return 0;
            case ["fetch"]:
                await builder.FetchAll();
                return 0;
            case ["fetch", var name]:
                if (Builder.Sources.All(s => s.Command != name))
                {
                    log.WriteLine($"不明な取得元: {name}（{string.Join(", ", Builder.Sources.Select(s => s.Command))}）");
                    return 1;
                }
                await builder.FetchAll([name]);
                return 0;
            case ["geocode"]:
                await builder.RunGeocode();
                return 0;
            case ["json"]:
                builder.GenerateJson(DateTimeOffset.UtcNow);
                return 0;
            default:
                log.WriteLine("使い方:");
                log.WriteLine("  yuzuriha                 # 配信 (PORT、既定 5173)");
                log.WriteLine("  yuzuriha build           # 取得 → 住所検索 → map.json");
                log.WriteLine("  yuzuriha fetch           # すべての取得元から取得する");
                log.WriteLine("  yuzuriha fetch <名前>    # 1 つの取得元だけ取得する");
                log.WriteLine("  yuzuriha geocode         # 座標が無い物件の住所を引く");
                log.WriteLine("  yuzuriha json            # 生データから map.json を作る");
                log.WriteLine("");
                log.WriteLine("取得元:");
                foreach (var source in Builder.Sources) log.WriteLine($"  {source.Command,-4} {source.Label}");
                return 1;
        }
    }

    /// <summary><c>Number(Bun.env.X ?? 既定)</c> ミリ秒</summary>
    static TimeSpan Delay(string? value, double fallback) =>
        Limits.Number(value, fallback) is var ms && double.IsFinite(ms) && ms > 0 ? TimeSpan.FromMilliseconds(ms) : TimeSpan.Zero;
}
