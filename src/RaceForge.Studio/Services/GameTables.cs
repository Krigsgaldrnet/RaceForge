using RaceForge.Studio.Formats;

namespace RaceForge.Studio.Services;

/// <summary>
/// The client's DB2 tables, read once from the local archives and kept. Each row is its record id followed by its
/// field values as text (array fields stay comma-joined); a table with a relationship map has the parent id last.
/// Encrypted sections are decrypted when the TACT key list has their key, else skipped.
/// </summary>
public static class GameTables
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, List<string[]>> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The rows of dbfilesclient/<paramref name="name"/>.db2, or null when it cannot be read. Call from a worker thread.</summary>
    public static List<string[]>? Rows(StudioSession session, string name)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(name, out var known))
                return known;
        }
        var listfile = WoWListfile.Find();
        if (listfile is null || !session.Casc.CanExtract)
            return null;
        var id = WoWListfile.FileDataId(listfile, $"dbfilesclient/{name}.db2");
        if (id is null || session.Casc.ReadSkippingEncrypted(id.Value) is not { Length: > 4 } bytes)
            return null;
        var load = WdcTable.ReadAll(name, bytes, System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        if (!load.Ok)
            return null;
        var rows = load.Rows.Select(row => new[] { row.Label }.Concat(row.Value.Split('|').Select(part => part.Trim())).ToArray()).ToList();
        lock (Gate)
            Cache[name] = rows;
        return rows;
    }

    /// <summary>Listfile paths for the given file ids, in one pass over the listfile.</summary>
    public static Dictionary<uint, string> Names(IReadOnlySet<uint> ids)
    {
        var names = new Dictionary<uint, string>();
        var listfile = WoWListfile.Find();
        if (listfile is null || ids.Count == 0)
            return names;
        foreach (var line in File.ReadLines(listfile))
        {
            var split = line.IndexOf(';');
            if (split > 0 && uint.TryParse(line.AsSpan(0, split), out var id) && ids.Contains(id))
                names[id] = line[(split + 1)..];
        }
        return names;
    }

    public static int Int(string[] row, int index) => index < row.Length && int.TryParse(row[index], out var value) ? value : 0;

    public static int[] Ints(string[] row, int index) =>
        index < row.Length ? row[index].Split(',').Select(part => int.TryParse(part, out var value) ? value : 0).ToArray() : [];
}
