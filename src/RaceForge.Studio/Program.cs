using Avalonia;
using RaceForge.Studio.Formats;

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
