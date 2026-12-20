using Yuzuriha;
<<<<<<< HEAD
using Yuzuriha.Collect;

// 引数を付けると収集のサブコマンド (CronJob が同じイメージで動かす)。無ければ配信
if (args.Length > 0) return await Cli.Run(args, Environment.GetEnvironmentVariable, Console.Out);
=======
>>>>>>> origin/main

var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var p) ? p : 5173;
var app = App.Build(port, Directory.GetCurrentDirectory());
Console.WriteLine($"http://localhost:{port}/");
app.Run();
<<<<<<< HEAD
return 0;
=======
>>>>>>> origin/main
