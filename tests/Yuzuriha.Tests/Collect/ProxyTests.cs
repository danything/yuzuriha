using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Yuzuriha.Collect;

namespace Yuzuriha.Tests.Collect;

/// <summary>
/// HTTPS_PROXY (README の「国内プロキシ」と同じ https の形 + Basic 認証) を通るか。
/// 試験のプロキシは TLS で受けて CONNECT を確かめ、トンネルの先も自分で TLS を受けて答える (外には出ない)
/// </summary>
[TestClass]
public sealed class ProxyTests
{
    const string User = "user";
    const string Password = "p@ss w:1";

    [TestMethod]
    public async Task httpsのプロキシにBasic認証でCONNECTする()
    {
        await using var proxy = new TlsConnectProxy($"{User}:{Password}");
        var handler = Fetcher.CreateHandler($"https://{User}:{Uri.EscapeDataString(Password)}@localhost:{proxy.Port}");
        // 試験の証明書は自己署名なので、プロキシとトンネルの先のどちらも信じる
        handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        using var http = Fetcher.CreateClient(handler);

        var text = await new Fetcher(http, TimeSpan.Zero).GetText("https://example.test/pages/24/", "試験");

        Assert.AreEqual("GET /pages/24/ via proxy", text);
        Assert.Contains("CONNECT example.test:443 auth=ok", proxy.Log);
    }

    [TestMethod]
    public async Task 資格情報が違えば407で止まる()
    {
        await using var proxy = new TlsConnectProxy($"{User}:{Password}");
        var handler = Fetcher.CreateHandler($"https://{User}:wrong@localhost:{proxy.Port}");
        handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        using var http = Fetcher.CreateClient(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => new Fetcher(http, TimeSpan.Zero).GetText("https://example.test/", "試験"));
        Assert.DoesNotContain("auth=ok", proxy.Log);
    }

    [TestMethod]
    public void 空なら既定のまま() => Assert.IsNull(Fetcher.CreateHandler("").Proxy);

    [TestMethod]
    [DataRow("proxy.example:8443")]
    [DataRow("socks5://proxy.example:1080")]
    public void 読めない値は環境変数の誤りと分かるように落とす(string value) =>
        Assert.Contains("HTTPS_PROXY", Assert.ThrowsExactly<ArgumentException>(() => Fetcher.CreateHandler(value)).Message);

    [TestMethod]
    public async Task 読めない値ならサブコマンドは終了コード2で止まる()
    {
        var log = new StringWriter();
        Assert.AreEqual(2, await Cli.Run(["json"], name => name == "HTTPS_PROXY" ? "proxy.example:8443" : null, log, dataDir: Path.GetTempPath()));
        Assert.Contains("HTTPS_PROXY", log.ToString());
    }

    /// <summary>TLS で受け、Basic 認証つきの CONNECT だけを通す。トンネルの先は自分で TLS を受けて道を返す</summary>
    sealed class TlsConnectProxy : IAsyncDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly X509Certificate2 cert;
        readonly string expected;
        readonly Task loop;
        readonly List<string> log = [];

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public List<string> Log
        {
            get { lock (log) return [.. log]; }
        }

        public TlsConnectProxy(string credentials)
        {
            expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials));
            using var key = RSA.Create(2048);
            var req = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            cert = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
            listener.Start();
            loop = Accept();
        }

        async Task Accept()
        {
            try
            {
                while (true) _ = Serve(await listener.AcceptTcpClientAsync());
            }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
        }

        async Task Serve(TcpClient client)
        {
            try
            {
                using var _ = client;
                await using var ssl = new SslStream(client.GetStream());
                await ssl.AuthenticateAsServerAsync(cert);
                var lines = await ReadHead(ssl);
                var auth = lines.FirstOrDefault(l => l.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase))?.Split(':', 2)[1].Trim();
                lock (log) log.Add($"{string.Join(' ', lines[0].Split(' ').Take(2))} auth={(auth == expected ? "ok" : auth is null ? "none" : "bad")}");
                if (auth != expected)
                {
                    await ssl.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"test\"\r\nContent-Length: 0\r\n\r\n"));
                    return;
                }
                await ssl.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n"));

                await using var inner = new SslStream(ssl);
                await inner.AuthenticateAsServerAsync(cert);
                var request = await ReadHead(inner);
                var body = Encoding.UTF8.GetBytes($"{string.Join(' ', request[0].Split(' ').Take(2))} via proxy");
                await inner.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                await inner.WriteAsync(body);
            }
            catch (IOException) { }
            catch (AuthenticationException) { }
            catch (ObjectDisposedException) { }
        }

        static async Task<string[]> ReadHead(Stream stream)
        {
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(one) == 1) head.Append((char)one[0]);
            return head.ToString().Split("\r\n");
        }

        public async ValueTask DisposeAsync()
        {
            listener.Stop();
            await loop;
            cert.Dispose();
        }
    }
}
