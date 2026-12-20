using System.Net;
using Yuzuriha.Collect;

namespace Yuzuriha.Tests.Collect;

/// <summary>取得や住所検索が失敗したとき (golden の通しでは通らない道)</summary>
[TestClass]
public sealed class FailureTests
{
    static readonly string Http = Path.Combine(AppContext.BaseDirectory, "Fixtures", "http");

    static Func<string, string?> NoDelay => name => name.EndsWith("_DELAY_MS", StringComparison.Ordinal) ? "0" : null;

    /// <summary>URL が当たるものだけ 500 を返し、ほかは fixture へ回す</summary>
    sealed class Failing(Func<string, bool> fails, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            fails(request.RequestUri!.OriginalString)
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError))
                : base.SendAsync(request, cancellationToken);
    }

    static async Task<(int Code, string Log, string Data)> Run(string[] args, Func<string, bool> fails, DirectoryInfo dir)
    {
        var data = Path.Combine(dir.FullName, "data");
        var log = new StringWriter();
        var code = await Cli.Run(args, NoDelay, log, new Failing(fails, new StubHandler(Http)), data);
        return (code, log.ToString(), data);
    }

    [TestMethod]
    public async Task 取れない取得元があっても残りは取る()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var (code, log, data) = await Run(["fetch"], url => url.StartsWith("https://ieichiba.com/", StringComparison.Ordinal), dir);
            Assert.AreEqual(0, code);
            Assert.Contains("家いちば: 家いちば /tags/0-100manyen: HTTP 500", log);
            Assert.IsFalse(File.Exists(Path.Combine(data, "ieichiba.json")));
            foreach (var name in new[] { "fieldmatching", "makedosan", "nisumel", "zenkokuzeroen" })
                Assert.IsTrue(File.Exists(Path.Combine(data, $"{name}.json")), name);
        }
        finally { dir.Delete(true); }
    }

    [TestMethod]
    public async Task 住所検索の失敗は覚えず次にまた引く()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            Func<string, bool> gsiDown = url => url.StartsWith("https://msearch.gsi.go.jp/", StringComparison.Ordinal) && url.Contains("%E7%A6%8F%E5%B3%B6", StringComparison.Ordinal);
            await Run(["fetch"], _ => false, dir);
            var (code, log, data) = await Run(["geocode"], gsiDown, dir);
            Assert.AreEqual(0, code);
            Assert.Contains("福島県天栄村: 住所検索: HTTP 500", log);
            var cache = File.ReadAllText(Path.Combine(data, "geocode-cache.json"));
            Assert.DoesNotContain("福島県天栄村", cache);
            Assert.Contains("山形県尾花沢市大字延沢", cache);

            (_, log, _) = await Run(["geocode"], _ => false, dir);
            Assert.Contains("住所検索: 1 件を問い合わせます", log);
        }
        finally { dir.Delete(true); }
    }

    [TestMethod]
    [DataRow("nope")]
    [DataRow("fetch", "xx")]
    public async Task 知らないコマンドは使い方を出して1で終わる(params string[] args)
    {
        var log = new StringWriter();
        Assert.AreEqual(1, await Cli.Run(args, NoDelay, log, new StubHandler(Http), Path.GetTempPath()));
        Assert.Contains(args.Length == 1 ? "使い方:" : "不明な取得元: xx", log.ToString());
    }
}
