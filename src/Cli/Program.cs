using ConsoleAppFramework;

namespace MeOwVERsE.Cli;

internal static class Program
{
    private static void Main(string[] args)
    {
        var app = ConsoleApp.Create();
        app.Add("version", () => Console.WriteLine("MeOwVERsE.Cli 0.1.0"));
        app.Run(args);
    }
}
