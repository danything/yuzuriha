using System.Net;
using System.Text.Json;

namespace Yuzuriha.Tests.Collect;

/// <summary>
/// 試験の外の HTTP。Fixtures/http/routes.json の道 (方法・URL・本文) に当たれば fixture を返す。
/// tools/golden.ts (Bun 版で golden を作る) と同じ決まり。国土地理院の住所検索は gsi.json から返す
/// </summary>
sealed class StubHandler : HttpMessageHandler
{
    const string Gsi = "https://msearch.gsi.go.jp/address-search/AddressSearch?q=";
    readonly string dir;
    readonly JsonElement routes;
    readonly JsonElement gsi;

    public List<string> Requests { get; } = [];

    public StubHandler(string dir)
    {
        this.dir = dir;
        routes = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "routes.json"))).RootElement;
        gsi = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "gsi.json"))).RootElement;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.OriginalString;
        var method = request.Method.Method;
        lock (Requests) Requests.Add($"{method} {url}");
        Assert.AreEqual(Yuzuriha.Collect.Fetcher.UserAgent, request.Headers.UserAgent.ToString());

        if (url.StartsWith(Gsi, StringComparison.Ordinal))
        {
            var q = Uri.UnescapeDataString(url[Gsi.Length..]);
            return Json(gsi.TryGetProperty(q, out var hit) ? hit.GetRawText() : "[]");
        }

        JsonElement? body = request.Content is null ? null : JsonDocument.Parse(await request.Content.ReadAsStringAsync(cancellationToken)).RootElement;
        foreach (var route in routes.EnumerateArray())
        {
            if (route.GetProperty("method").GetString() != method || route.GetProperty("url").GetString() != url) continue;
            var expected = route.TryGetProperty("body", out var b) ? b : (JsonElement?)null;
            if (expected is null != body is null) continue;
            if (expected is { } e && body is { } actual && !JsonElement.DeepEquals(e, actual)) continue;
            var res = new HttpResponseMessage((HttpStatusCode)(route.TryGetProperty("status", out var s) ? s.GetInt32() : 200))
            {
                Content = new StringContent(File.ReadAllText(Path.Combine(dir, route.GetProperty("file").GetString()!))),
            };
            if (route.TryGetProperty("headers", out var headers))
                foreach (var h in headers.EnumerateObject()) res.Headers.TryAddWithoutValidation(h.Name, h.Value.GetString());
            return res;
        }
        // フィールドマッチングの載っていない都道府県は 0 件
        if (url.StartsWith("https://fieldmatching.klc1809.com/api/property/search", StringComparison.Ordinal))
            return Json("""{"success":true,"data":{"current_page":1,"last_page":1,"total":0,"data":[]}}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("Not Found") };
    }

    static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };
}
