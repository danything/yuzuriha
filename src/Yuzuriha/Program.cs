using Yuzuriha;
using Yuzuriha.Collect;

// 引数を付けると収集のサブコマンド (CronJob が同じイメージで動かす)。無ければ配信
if (args.Length > 0) return await Cli.Run(args, Environment.GetEnvironmentVariable, Console.Out);

var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var p) ? p : 5173;
var app = await App.Build(port, Path.Combine(Directory.GetCurrentDirectory(), "data"));
Console.WriteLine($"http://localhost:{port}/");
await app.RunAsync();
return 0;
