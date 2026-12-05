using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace RaceForge.Studio.Formats;

/// <summary>
/// One WDBC ChrRaces row, 69 columns and 276 bytes, in the order ChrRacesRec::Read uses on races-port.
/// Localized names are the 16 file columns plus the flag dword. A missing value is not stored as 0.
/// </summary>
public static class ChrRacesDbc
{
    public const int ColumnCount = 69;
    public const int RowBytes = 276;
    public const string FileName = "ChrRaces.dbc";

    public readonly record struct Column(string ReportName, string Key, bool Text, string? Alias);

    public static IReadOnlyList<Column> Columns { get; } = BuildColumns();

    public static byte[]? TryBuild(ProjectRace race, List<string> missing)
    {
        if (Columns.Count != ColumnCount || ColumnCount * 4 != RowBytes)
            throw new InvalidOperationException("ChrRaces column count is not the 69-column, 276-byte row.");

        var ints = new int[ColumnCount];
        var texts = new string[ColumnCount];
        var before = missing.Count;
        for (var i = 0; i < Columns.Count; i++)
        {
            var column = Columns[i];
            if (!race.TryGet(column.Key, out var stored) && (column.Alias is null || !race.TryGet(column.Alias, out stored)))
            {
                missing.Add(column.ReportName);
                continue;
            }
            if (column.Text)
            {
                if (stored.Contains('\0'))
                {
                    missing.Add(column.ReportName);
                    continue;
                }
                texts[i] = stored;
                continue;
            }
            if (!int.TryParse(stored, NumberStyles.Integer, CultureInfo.InvariantCulture, out ints[i]))
                missing.Add(column.ReportName);
        }
        if (missing.Count != before)
            return null;

        var offsets = new Dictionary<string, int>(StringComparer.Ordinal);
        var block = new List<byte>();
        int Intern(string text)
        {
            if (offsets.TryGetValue(text, out var known))
                return known;
            var at = block.Count;
            offsets[text] = at;
            block.AddRange(Encoding.UTF8.GetBytes(text));
            block.Add(0);
            return at;
        }

        var record = new byte[RowBytes];
        for (var i = 0; i < ColumnCount; i++)
        {
            var value = Columns[i].Text ? Intern(texts[i]) : ints[i];
            BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(i * 4), value);
        }

        var file = new byte[20 + RowBytes + block.Count];
        "WDBC"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), ColumnCount);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(12), RowBytes);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), block.Count);
        record.CopyTo(file, 20);
        block.ToArray().CopyTo(file, 20 + RowBytes);
        if (!RoundTrip(file, ints, texts))
        {
            missing.Add("ChrRaces.dbc");
            return null;
        }
        return file;
    }

    private static bool RoundTrip(byte[] file, int[] ints, string[] texts)
    {
        if (file.Length < 20 + RowBytes)
            return false;
        if (Encoding.ASCII.GetString(file, 0, 4) != "WDBC")
            return false;
        if (BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4)) != 1)
            return false;
        if (BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8)) != ColumnCount)
            return false;
        if (BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(12)) != RowBytes)
            return false;
        var stringBytes = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(16));
        if (stringBytes < 0 || file.Length != 20 + RowBytes + stringBytes)
            return false;
        var stringAt = 20 + RowBytes;
        for (var i = 0; i < ColumnCount; i++)
        {
            var value = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(20 + i * 4));
            if (!Columns[i].Text)
            {
                if (value != ints[i])
                    return false;
                continue;
            }
            if (value < 0 || value >= stringBytes)
                return false;
            var at = stringAt + value;
            var end = at;
            var limit = stringAt + stringBytes;
            while (end < limit && file[end] != 0)
                end++;
            if (Encoding.UTF8.GetString(file, at, end - at) != texts[i])
                return false;
        }
        return true;
    }

    private static Column[] BuildColumns()
    {
        var columns = new List<Column>
        {
            new("ChrRaces.m_id", "m_id", false, "raceId"),
            new("ChrRaces.m_flags", "m_flags", false, null),
            new("ChrRaces.m_factionID", "m_factionID", false, null),
            new("ChrRaces.m_explorationSoundID", "m_explorationSoundID", false, null),
            new("ChrRaces.m_maleDisplayID", "m_maleDisplayID", false, null),
            new("ChrRaces.m_femaleDisplayID", "m_femaleDisplayID", false, null),
            new("ChrRaces.m_clientPrefix", "m_clientPrefix", true, null),
            new("ChrRaces.m_baseLanguage", "m_baseLanguage", false, null),
            new("ChrRaces.m_creatureType", "m_creatureType", false, null),
            new("ChrRaces.m_resSicknessSpellID", "m_resSicknessSpellID", false, null),
            new("ChrRaces.m_splashSoundID", "m_splashSoundID", false, null),
            new("ChrRaces.m_clientFileString", "m_clientFileString", true, null),
            new("ChrRaces.m_cinematicSequenceID", "m_cinematicSequenceID", false, null),
            new("ChrRaces.m_alliance", "m_alliance", false, null)
        };
        AddLocales(columns, "m_name", "name");
        columns.Add(new Column("ChrRaces.m_nameFlags", "m_nameFlags", false, null));
        AddLocales(columns, "m_nameFemale", null);
        columns.Add(new Column("ChrRaces.m_nameFemaleFlags", "m_nameFemaleFlags", false, null));
        AddLocales(columns, "m_nameMale", null);
        columns.Add(new Column("ChrRaces.m_nameMaleFlags", "m_nameMaleFlags", false, null));
        columns.Add(new Column("ChrRaces.m_facialHairCustomization[0]", "m_facialHairCustomization_0", true, null));
        columns.Add(new Column("ChrRaces.m_facialHairCustomization[1]", "m_facialHairCustomization_1", true, null));
        columns.Add(new Column("ChrRaces.m_hairCustomization", "m_hairCustomization", true, null));
        columns.Add(new Column("ChrRaces.m_requiredExpansion", "m_requiredExpansion", false, null));
        return columns.ToArray();
    }

    private static void AddLocales(List<Column> columns, string field, string? firstAlias)
    {
        for (var locale = 0; locale < 16; locale++)
        {
            columns.Add(new Column(
                $"ChrRaces.{field}[{locale}]",
                $"{field}_{locale}",
                true,
                locale == 0 ? firstAlias : null));
        }
    }
}
