using System.Buffers.Binary;
using System.Text;

namespace RaceForge.Studio.Formats;

public sealed record DbcLoad(bool Ok, string Message, IReadOnlyList<(string Label, string Value)> Rows);

/// <summary>
/// Reads WDBC and WDC1 through WDC5 tables. Other magics are named and not turned into rows.
/// </summary>
public static class DbcTable
{
    public const int MaxRows = 40;

    public static DbcLoad Read(string path) => Read(path, null, MaxRows);

    /// <summary>
    /// An empty query shows the first <see cref="MaxRows"/> records.
    /// A query walks the decoded records and keeps rows whose label or value contains it, up to <paramref name="matchLimit"/>.
    /// </summary>
    public static DbcLoad Read(string path, string? query, int matchLimit)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return new DbcLoad(false, $"Could not read {path}. {ex.Message}", []);
        }
        if (file.Length < 4)
            return new DbcLoad(false, $"{path} is {file.Length} bytes. A DBC header starts with a 4-byte magic.", []);
        var magic = Encoding.ASCII.GetString(file, 0, 4);
        if (magic is "WDC1" or "WDC2" or "WDC3" or "WDC4" or "WDC5")
            return WdcTable.Read(path, file, magic, query, matchLimit);
        if (magic != "WDBC")
            return new DbcLoad(false, $"{path} starts with {magic}. This reader shows WDBC and WDC1 through WDC5 rows. {magic} rows were not decoded.", []);
        if (file.Length < 20)
            return new DbcLoad(false, $"{path} starts with WDBC and is {file.Length} bytes. The header is 20 bytes. No rows were decoded.", []);

        var recordCount = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        var fieldCount = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8));
        var recordSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(12));
        var stringBytes = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(16));
        if (recordCount < 0 || fieldCount < 0 || recordSize < 0 || stringBytes < 0)
            return new DbcLoad(false, $"{path} has a negative WDBC count. No rows were decoded.", []);
        var recordsBytes = (long)recordCount * recordSize;
        if (20L + recordsBytes + stringBytes != file.Length)
            return new DbcLoad(false, $"{path} is {file.Length} bytes. The WDBC header says {recordCount} records of {recordSize} bytes and a {stringBytes}-byte string block, which does not match. No rows were decoded.", []);
        if (fieldCount == 0 || recordSize != fieldCount * 4)
            return new DbcLoad(false, $"{path} has {fieldCount} fields and a {recordSize}-byte record. This reader shows records made of 4-byte fields. No rows were decoded.", []);

        var stringStart = 20 + (int)recordsBytes;
        var needle = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        var limit = needle is null ? MaxRows : Math.Max(1, matchLimit);
        var rows = new List<(string, string)>();
        var scan = needle is null ? Math.Min(recordCount, limit) : recordCount;
        for (var record = 0; record < scan && rows.Count < limit; record++)
        {
            var cells = new string[fieldCount];
            for (var field = 0; field < fieldCount; field++)
            {
                var value = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(20 + record * recordSize + field * 4));
                cells[field] = Cell(file, stringStart, stringBytes, value);
            }
            var label = $"Record {record}";
            var text = string.Join(" | ", cells);
            if (needle is not null && !Contains(label, text, needle))
                continue;
            rows.Add((label, text));
        }
        var message = $"{Path.GetFileName(path)} is WDBC, {recordCount} records, {fieldCount} fields, {recordSize}-byte rows.";
        if (needle is null)
        {
            if (recordCount > scan)
                message += $" The first {scan} records are shown.";
        }
        else
            message += MatchNote(rows.Count, needle, limit);
        return new DbcLoad(true, message, rows);
    }

    private static string Cell(byte[] file, int stringStart, int stringBytes, uint value)
    {
        if (value >= (uint)stringBytes)
            return value.ToString();
        var at = stringStart + (int)value;
        var end = stringStart + stringBytes;
        var text = new StringBuilder();
        while (at < end && file[at] != 0)
        {
            var b = file[at++];
            if (b < 32 || b > 126)
                return value.ToString();
            text.Append((char)b);
        }
        return text.Length == 0 ? value.ToString() : text.ToString();
    }

    internal static bool Contains(string label, string text, string needle) =>
        (label + " " + text).Contains(needle, StringComparison.OrdinalIgnoreCase);

    internal static string MatchNote(int count, string needle, int limit)
    {
        var note = $" {count} decoded rows contain \"{needle}\".";
        if (count == limit)
            note += $" The scan stopped at {limit} matches.";
        return note;
    }
}
