using Orbita.Dev.Cli;

var seconds = int.TryParse(Environment.GetEnvironmentVariable("ORBITA_TIMEOUT_SECONDS"), out var s) && s > 0 ? s : 120;
using var handler = new SocketsHttpHandler();
var app = new CliApp(handler, TimeSpan.FromSeconds(seconds), new ProcessGit(), Console.Out, Console.Error, Environment.GetEnvironmentVariable);
return await app.RunAsync(args);
