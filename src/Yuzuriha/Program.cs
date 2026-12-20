using Yuzuriha;

var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var p) ? p : 5173;
var app = App.Build(port, Directory.GetCurrentDirectory());
Console.WriteLine($"http://localhost:{port}/");
app.Run();
