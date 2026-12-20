using System.Net;
using System.Text;
using System.Text.Json;

namespace Yuzuriha.Collect;

/// <summary>
/// 取得元への問い合わせ。相手は 5 サイトとも別々の作りだが、名乗り方と間隔の空け方は同じでいいので、ここにまとめる。
/// 名乗りと待ちは住所検索 (Geocoder) からも使う
/// </summary>
public sealed class Fetcher(HttpClient http, TimeSpan delay)
{
    /// <summary>ヘッダに非 ASCII は入れられないので英字で名乗る</summary>
    public const string UserAgent = "yuzuriha/1.0 (personal map project; +https://github.com/danything/yuzuriha)";

    /// <summary>取得の間隔。相手のサイトに負荷をかけないための待ち</summary>
    public TimeSpan Delay => delay;

    public Task Sleep() => Sleep(delay);

    public static Task Sleep(TimeSpan time) => time > TimeSpan.Zero ? Task.Delay(time) : Task.CompletedTask;

    /// <summary>外の HTTP。圧縮は勝手に戻す。HTTPS_PROXY は .NET が環境変数から読む (README の「国内プロキシ」)</summary>
    public static HttpClient CreateClient(HttpMessageHandler? handler = null) =>
        new(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromMinutes(2),
        };

    public async Task<HttpResponseMessage> Send(HttpMethod method, string url, string? accept = null, string? jsonBody = null)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("user-agent", UserAgent);
        req.Headers.TryAddWithoutValidation("accept", accept ?? "*/*");
        if (jsonBody is not null) req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        return await http.SendAsync(req);
    }

    public async Task<string> GetText(string url, string label)
    {
        using var res = await Send(HttpMethod.Get, url);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{label}: HTTP {(int)res.StatusCode}");
        return await res.Content.ReadAsStringAsync();
    }

    /// <summary>wp-json の投稿一覧。総ページ数はヘッダにしか入っていない。負動産の掲示板と NISUMEL がどちらもこの形</summary>
    public async Task<(List<JsonElement> Posts, int TotalPages)> WpPosts(string baseUrl, IEnumerable<(string, string)> parameters, string label)
    {
        // URLSearchParams と同じ並びと逃がし方 (per_page, _embed, …)
        var query = string.Join('&', new[] { ("per_page", "100"), ("_embed", "wp:featuredmedia") }.Concat(parameters)
            .Select(p => $"{FormEncode(p.Item1)}={FormEncode(p.Item2)}"));
        using var res = await Send(HttpMethod.Get, $"{baseUrl}/wp-json/wp/v2/posts?{query}", "application/json");
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{label}: HTTP {(int)res.StatusCode}");
        var posts = Json.ReadList(await res.Content.ReadAsStringAsync());
        var total = res.Headers.TryGetValues("x-wp-totalpages", out var values) ? Js.Number(values.First()) : 1;
        return (posts, double.IsFinite(total) ? (int)total : 1);
    }

    /// <summary>application/x-www-form-urlencoded (URLSearchParams の toString)</summary>
    static string FormEncode(string text)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            var c = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(c) || c is '*' or '-' or '.' or '_')) sb.Append(c);
            else if (c == ' ') sb.Append('+');
            else sb.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }
}
