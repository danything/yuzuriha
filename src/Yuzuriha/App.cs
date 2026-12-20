namespace Yuzuriha;

/// <summary>配信を組む。Program.cs とテストが同じものを使う</summary>
public static class App
{
    public static WebApplication Build(int port, string root, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://*:{port}");
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.Hosting", LogLevel.Warning);
        configure?.Invoke(builder);
        var app = builder.Build();
        var site = LoadSite(root);
        app.Run(site.Serve);
        return app;
    }

    /// <summary>
    /// index.html と assets/ は起動時にあるものを読んで持つ (イメージの中身は変わらない)。
    /// assets/ は下のフォルダまで走査する。走査した名前としか照合しないので、パスを組み立てるのと違って <c>..</c> は入らない
    /// </summary>
    public static Site LoadSite(string root)
    {
        var assets = new Dictionary<string, Resource>(StringComparer.Ordinal);
        var dir = Path.Combine(root, "assets");
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetRelativePath(dir, file).Replace('\\', '/');
                assets[name] = new Resource(File.ReadAllBytes(file), Resource.TypeOf(name));
            }
        }
        else Console.Error.WriteLine("assets/ がありません。先に bun build-web.ts を実行してください");

        var html = File.ReadAllText(Path.Combine(root, "index.html"));
        var page = Resource.Text(
            Versioning.StampAssetUrls(html, name => assets.TryGetValue(name, out var a) ? a.Version : null),
            "text/html;charset=utf-8");
        return new Site(page, assets, new MapData(Path.Combine(root, "data", "map.json")));
    }
}
