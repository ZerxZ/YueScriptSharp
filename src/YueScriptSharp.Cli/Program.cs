using System.Text;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = Encoding.UTF8;

var app = new YueScriptSharp.Cli.YueCliApp(Console.In, Console.Out, Console.Error);
return app.Run(args);
