namespace Yuzuriha;

/// <summary>配信を組む。Program.cs とテストが同じものを使う</summary>
public static class App
{
    public static async Task<WebApplication> Build(int port, string dataDir, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://*:{port}");
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.Hosting", LogLevel.Warning);
        configure?.Invoke(builder);
        var app = builder.Build();
        var assets = Assets.Load();
        var site = new Site(await Assets.Page(assets), assets, new MapData(Path.Combine(dataDir, "map.json")));
        app.Run(site.Serve);
        return app;
    }
}
