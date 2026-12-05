using System.Text.Json;

namespace RaceForge.Studio.Formats;

public sealed class RacialSpell
{
    public string Source { get; set; } = "";
    public string SpellId { get; set; } = "";
    public string RowText { get; set; } = "";
    public string VisualSpellId { get; set; } = "";
    public string Notes { get; set; } = "";

    public string Label
    {
        get
        {
            var visual = string.IsNullOrWhiteSpace(VisualSpellId) ? "" : $", visuals {VisualSpellId}";
            var id = string.IsNullOrWhiteSpace(SpellId) ? "no id" : SpellId;
            return id + visual;
        }
    }

    public override string ToString() => Label;
}

public sealed record SpellHit(string Label, string Text)
{
    public override string ToString() => string.IsNullOrWhiteSpace(Text) ? Label : Label + ": " + Text;
}

/// <summary>
/// A copy of spell rows the user picked. The client and server files are not rewritten.
/// </summary>
public static class RacialSpells
{
    public const string RelativePath = "Metadata/racial-spells.json";

    public static string PathFor(string projectDirectory) =>
        Path.Combine(projectDirectory, RelativePath.Replace('/', Path.DirectorySeparatorChar));

    public static List<RacialSpell> Load(string? projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory))
            return [];
        var path = PathFor(projectDirectory);
        if (!File.Exists(path))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<RacialSpell>>(File.ReadAllText(path)) ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static string Save(string projectDirectory, IReadOnlyList<RacialSpell> spells)
    {
        var path = PathFor(projectDirectory);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, JsonSerializer.Serialize(spells, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    public static (bool Ok, string Message, IReadOnlyList<SpellHit> Hits) ReadTable(string path, string query)
    {
        if (!File.Exists(path))
            return (false, "That spell file is not on disk. Nothing was listed.", []);
        var info = new FileInfo(path);
        if (info.Length > 48L * 1024 * 1024)
            return (false, $"{path} is {info.Length} bytes. This reader stops at 48 MB, so this file was not decoded.", []);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return (false, ex.Message + " Nothing was listed.", []);
        }
        if (bytes.Length < 4)
            return (false, "The file is shorter than a DBC magic. Nothing was listed.", []);
        var magic = System.Text.Encoding.ASCII.GetString(bytes, 0, 4);
        var needle = query.Trim();
        DbcLoad load = magic is "WDC1" or "WDC2" or "WDC3" or "WDC4" or "WDC5"
            ? WdcTable.Read(path, bytes, magic, needle, 200)
            : DbcTable.Read(path, needle, 200);
        var hits = new List<SpellHit>();
        foreach (var row in load.Rows)
            hits.Add(new SpellHit(row.Label, row.Value));
        return (load.Ok || hits.Count > 0, load.Message, hits);
    }

    public static IReadOnlyList<string> SearchSql(string text, string query, int cap = 200)
    {
        var needle = query.Trim();
        if (needle.Length == 0)
            return [];
        var hits = new List<string>();
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (!line.Contains(needle, StringComparison.OrdinalIgnoreCase))
                continue;
            hits.Add(line.Trim());
            if (hits.Count == cap)
                break;
        }
        return hits;
    }
}
