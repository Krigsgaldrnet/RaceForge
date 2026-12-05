using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace RaceForge.Studio.Services;

/// <summary>
/// Shows "RaceForge Studio" on the user's Discord profile while the app runs (Discord Rich Presence), with the
/// RaceForge logo and two buttons: Buy me a coffee and the RaceForge Discord. It talks to the Discord desktop app
/// on this computer through its local pipe (discord-ipc-0..9); nothing goes over the network from here, and when
/// Discord is not running it quietly tries again later. Nothing about the user's projects is shared.
/// </summary>
public static class DiscordPresence
{
    /// <summary>
    /// The Discord application whose name and art the profile shows. Created at https://discord.com/developers/applications;
    /// its Rich Presence art needs an image named <see cref="LargeImage"/>. Empty turns the feature off.
    /// </summary>
    public const string ApplicationId = "1578878018330300710";
    public const string LargeImage = "raceforge";
    public const string CoffeeUrl = "https://buymeacoffee.com/ilusixne";
    public const string DiscordUrl = "https://discord.gg/CkV2EYxfMj";

    private static readonly long StartedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static CancellationTokenSource? _running;

    /// <summary>Starts or stops showing the app on Discord. Safe to call again when the setting changes.</summary>
    public static void Enable(bool on, Action<string>? log = null)
    {
        _running?.Cancel();
        _running = null;
        if (!on || ApplicationId.Length == 0)
            return;
        var cancel = new CancellationTokenSource();
        _running = cancel;
        _ = Task.Run(() => RunAsync(cancel.Token, log));
    }

    /// <summary>The SET_ACTIVITY message: what the profile shows.</summary>
    public static string ActivityJson(int pid, long startUnix) => JsonSerializer.Serialize(new
    {
        cmd = "SET_ACTIVITY",
        nonce = Guid.NewGuid().ToString(),
        args = new
        {
            pid,
            activity = new
            {
                details = "Forging a custom WoW race",
                state = "RaceForge Studio",
                timestamps = new { start = startUnix },
                assets = new { large_image = LargeImage, large_text = "RaceForge Studio" },
                buttons = new[]
                {
                    new { label = "Buy me a coffee", url = CoffeeUrl },
                    new { label = "Join the RaceForge Discord", url = DiscordUrl },
                },
            },
        },
    });

    private static async Task RunAsync(CancellationToken cancel, Action<string>? log)
    {
        var told = false;
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                await using var pipe = await ConnectAsync(cancel);
                if (pipe is not null)
                {
                    await SendAsync(pipe, 0, JsonSerializer.Serialize(new { v = 1, client_id = ApplicationId }), cancel);
                    await ReadAsync(pipe, cancel); // READY
                    await SendAsync(pipe, 1, ActivityJson(Environment.ProcessId, StartedUnix), cancel);
                    await ReadAsync(pipe, cancel);
                    if (!told)
                    {
                        log?.Invoke("Discord shows RaceForge Studio on your profile. Turn it off in Settings.");
                        told = true;
                    }
                    // Discord keeps the status while the pipe is open; reading notices when Discord closes.
                    while (!cancel.IsCancellationRequested && await ReadAsync(pipe, cancel))
                    {
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException or JsonException or EndOfStreamException)
            {
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static async Task<NamedPipeClientStream?> ConnectAsync(CancellationToken cancel)
    {
        for (var i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(200, cancel);
                return pipe;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                await pipe.DisposeAsync();
            }
        }
        return null;
    }

    /// <summary>One frame: opcode and length (little-endian int32 each), then the JSON.</summary>
    private static async Task SendAsync(Stream pipe, int opcode, string json, CancellationToken cancel)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame, 8);
        await pipe.WriteAsync(frame, cancel);
        await pipe.FlushAsync(cancel);
    }

    /// <summary>Reads and drops one frame. False when Discord closed the pipe.</summary>
    private static async Task<bool> ReadAsync(Stream pipe, CancellationToken cancel)
    {
        var header = new byte[8];
        if (await pipe.ReadAtLeastAsync(header, 8, throwOnEndOfStream: false, cancel) < 8)
            return false;
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
        if (length is < 0 or > 1 << 20)
            return false;
        var body = new byte[length];
        return await pipe.ReadAtLeastAsync(body, length, throwOnEndOfStream: false, cancel) == length;
    }
}
