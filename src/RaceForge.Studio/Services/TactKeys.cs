using System.Globalization;

namespace RaceForge.Studio.Services;

/// <summary>
/// The community list of TACT keys (https://github.com/wowdev/TACTKeys, the list wow.export uses), kept in
/// tactkeys.txt in the app data folder as "KEYNAME KEY" lines. With them, the encrypted rows of the client's tables
/// (the newest items and creatures) can be read. Fetched once when the file is missing; a failed fetch leaves those
/// rows unread, as before.
/// </summary>
public static class TactKeys
{
    public const string Url = "https://raw.githubusercontent.com/wowdev/TACTKeys/master/WoW.txt";
    private static readonly object Gate = new();
    private static Dictionary<ulong, byte[]>? _keys;

    public static string FilePath => Path.Combine(AppPaths.Root, "tactkeys.txt");

    public static byte[]? Get(ulong name)
    {
        lock (Gate)
        {
            _keys ??= Load();
            return _keys.GetValueOrDefault(name);
        }
    }

    public static int Count
    {
        get
        {
            lock (Gate)
                return (_keys ??= Load()).Count;
        }
    }

    private static Dictionary<ulong, byte[]> Load()
    {
        if (!File.Exists(FilePath))
            Fetch();
        var keys = new Dictionary<ulong, byte[]>();
        if (!File.Exists(FilePath))
            return keys;
        foreach (var line in File.ReadLines(FilePath))
            if (Parse(line) is { } pair)
                keys[pair.Name] = pair.Key;
        return keys;
    }

    /// <summary>"FA505078126ACB3E BDC51862ABED79B2DE48C8E7E66C6200", optionally followed by notes. Null for any other line.</summary>
    public static (ulong Name, byte[] Key)? Parse(string line)
    {
        var parts = line.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0].Length != 16 || parts[1].Length != 32
            || !ulong.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var name))
            return null;
        try
        {
            return (name, Convert.FromHexString(parts[1]));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static void Fetch()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            var text = http.GetStringAsync(Url).GetAwaiter().GetResult();
            if (text.Split('\n').Any(line => Parse(line) is not null))
            {
                Directory.CreateDirectory(AppPaths.Root);
                File.WriteAllText(FilePath, text);
            }
        }
        catch (Exception)
        {
            // Offline or blocked: encrypted rows stay unread.
        }
    }
}
