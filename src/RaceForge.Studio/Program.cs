using Avalonia;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Any(arg => arg == "--smoke"))
        {
            Environment.ExitCode = SmokeTest.Run();
            return;
        }
        if (args.Length >= 2 && args[0] == "--list-mpq")
        {
            using var casc = new CascLocalService();
            var result = casc.Open(args[1]);
            Console.WriteLine(result.Message);
            Console.WriteLine("MODELS " + result.Files.Count);
            Environment.ExitCode = result.Opened ? 0 : 1;
            return;
        }
        if (args.Any(arg => arg == "--download-listfile"))
        {
            Console.WriteLine("Downloading " + WoWListfile.CommunityUrl);
            var error = WoWListfile.DownloadAsync(new Progress<double>(share => Console.WriteLine($"{share:P0}"))).GetAwaiter().GetResult();
            Console.WriteLine(error is null ? "LISTFILE OK " + WoWListfile.DownloadPath : "LISTFILE FAIL " + error);
            Environment.ExitCode = error is null ? 0 : 1;
            return;
        }
        if (args.Any(arg => arg == "--mcp"))
        {
            // An AI client starts this with stdio; the tools run in the open app, which is started when it is not.
            Environment.ExitCode = McpBridge.Run();
            return;
        }
        if (args.Any(arg => arg == "--cdn-smoke"))
        {
            Environment.ExitCode = SmokeTest.RunCdn();
            return;
        }
        if (args.Length >= 2 && args[0] == "--write-fixture")
        {
            M2Fixture.WriteCube(args[1]);
            M2Fixture.WriteLookupProbe(args[1]);
            Console.WriteLine("Wrote version 264 cube and lookup probe in " + args[1]);
            return;
        }

        if (args.Length >= 2 && args[0] == "--write-sequence-fixture")
        {
            M2Fixture.WriteOneSequence(args[1]);
            Console.WriteLine("Wrote one-sequence model in " + args[1]);
            return;
        }

        if (args.Length >= 2 && args[0] == "--write-bone-fixture")
        {
            M2Fixture.WriteTwoBones(args[1]);
            Console.WriteLine("Wrote two-bone model in " + args[1]);
            return;
        }

        if (args.Length >= 2 && args[0] == "--write-texture-fixture")
        {
            M2Fixture.WriteTexturedCube(args[1]);
            Console.WriteLine("Wrote textured cube and palettized BLP in " + args[1]);
            return;
        }

        if (args.Length >= 2 && args[0] == "--write-dxt-fixture")
        {
            M2Fixture.WriteDxtCube(args[1]);
            Console.WriteLine("Wrote DXT1 cube in " + args[1]);
            return;
        }

        var desktopArgs = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--after" && i + 1 < args.Length)
            {
                // A restart (a new language): let the old copy exit first so its window, settings and MCP pipe are gone.
                if (int.TryParse(args[++i], out var pid))
                {
                    try { System.Diagnostics.Process.GetProcessById(pid).WaitForExit(15000); }
                    catch (ArgumentException) { }
                }
                continue;
            }
            if (args[i] == "--open" && i + 1 < args.Length)
            {
                App.OpenModelPath = args[++i];
                continue;
            }
            if (args[i] == "--project" && i + 1 < args.Length)
            {
                App.OpenProjectPath = args[++i];
                continue;
            }
            desktopArgs.Add(args[i]);
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(desktopArgs.ToArray());
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
