using System.Diagnostics;
using System.IO.Pipes;

namespace RaceForge.Studio.Services;

/// <summary>
/// "RaceForge.Studio.exe --mcp": what an AI client starts. It joins the open app's MCP pipe (McpHost), starting the app
/// when it is not open, then passes the client's JSON-RPC lines through both ways until the client closes stdin.
/// </summary>
public static class McpBridge
{
    public static int Run()
    {
        var pipe = Connect(500);
        if (pipe is null)
        {
            try
            {
                // Through the shell, so the app does not inherit the AI client's stdio pipes and keep them open after the bridge ends.
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("RaceForge Studio could not be started: " + ex.Message);
                return 1;
            }
            pipe = Connect(60000);
        }
        if (pipe is null)
        {
            Console.Error.WriteLine("RaceForge Studio did not open its MCP pipe within a minute.");
            return 1;
        }
        using (pipe)
        {
            var stdin = Console.OpenStandardInput();
            var stdout = Console.OpenStandardOutput();
            var up = Task.Run(async () =>
            {
                await stdin.CopyToAsync(pipe);
                pipe.WaitForPipeDrain();
            });
            var down = pipe.CopyToAsync(stdout);
            // The client closing stdin ends the session; the app closing ends it too.
            Task.WaitAny(up, down);
        }
        return 0;
    }

    private static NamedPipeClientStream? Connect(int timeoutMs)
    {
        var stop = Stopwatch.StartNew();
        while (true)
        {
            var pipe = new NamedPipeClientStream(".", McpHost.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                pipe.Connect(Math.Max(100, Math.Min(1000, timeoutMs - (int)stop.ElapsedMilliseconds)));
                return pipe;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                pipe.Dispose();
                if (stop.ElapsedMilliseconds >= timeoutMs)
                    return null;
                Thread.Sleep(250);
            }
        }
    }
}
