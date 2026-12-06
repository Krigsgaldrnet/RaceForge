using System.Buffers.Binary;
using System.Text;

namespace RaceForge.Studio.Formats;

/// <summary>A WDBC table of 4-byte fields plus a string block, so rows can be copied and written back.</summary>
public sealed class WdbcFile
{
    public int FieldCount { get; }
    public int RecordSize => FieldCount * 4;
    public List<byte[]> Records { get; } = [];
    public List<byte> Strings { get; } = [];

    public WdbcFile(int fieldCount) => FieldCount = fieldCount;

    public static WdbcFile? TryRead(byte[] file, out string error)
    {
        error = "";
        if (file.Length < 20 || Encoding.ASCII.GetString(file, 0, 4) != "WDBC")
        {
            error = "Not a WDBC file.";
            return null;
        }
        var count = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        var fields = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8));
        var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(12));
        var stringBytes = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(16));
        if (count < 0 || fields <= 0 || size != fields * 4 || stringBytes < 0)
        {
            error = "The WDBC header is not records of 4-byte fields.";
            return null;
        }
        if (20L + (long)count * size + stringBytes != file.Length)
        {
            error = "The WDBC size does not match the header.";
            return null;
        }
        var table = new WdbcFile(fields);
        for (var row = 0; row < count; row++)
        {
            var record = new byte[size];
            Buffer.BlockCopy(file, 20 + row * size, record, 0, size);
            table.Records.Add(record);
        }
        if (stringBytes > 0)
            table.Strings.AddRange(file.AsSpan(20 + count * size, stringBytes).ToArray());
        if (table.Strings.Count == 0)
            table.Strings.Add(0);
        return table;
    }

    public int IndexOfId(int id)
    {
        for (var i = 0; i < Records.Count; i++)
        {
            if (GetInt(i, 0) == id)
                return i;
        }
        return -1;
    }

    public int MaxId()
    {
        var max = 0;
        for (var i = 0; i < Records.Count; i++)
            max = Math.Max(max, GetInt(i, 0));
        return max;
    }

    public int GetInt(int row, int field) =>
        BinaryPrimitives.ReadInt32LittleEndian(Records[row].AsSpan(field * 4));

    public void SetInt(int row, int field, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(Records[row].AsSpan(field * 4), value);

    public string GetString(int row, int field)
    {
        var at = GetInt(row, field);
        if (at < 0 || at >= Strings.Count)
            return "";
        var end = at;
        while (end < Strings.Count && Strings[end] != 0)
            end++;
        return Encoding.UTF8.GetString(Strings.GetRange(at, end - at).ToArray());
    }

    public void SetString(int row, int field, string text)
    {
        text ??= "";
        var at = Strings.Count;
        Strings.AddRange(Encoding.UTF8.GetBytes(text));
        Strings.Add(0);
        SetInt(row, field, at);
    }

    public int AddClonedRow(int source)
    {
        Records.Add((byte[])Records[source].Clone());
        return Records.Count - 1;
    }

    public byte[] Write()
    {
        if (Strings.Count == 0)
            Strings.Add(0);
        var recordsBytes = Records.Count * RecordSize;
        var file = new byte[20 + recordsBytes + Strings.Count];
        "WDBC"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), Records.Count);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), FieldCount);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(12), RecordSize);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), Strings.Count);
        for (var i = 0; i < Records.Count; i++)
            Records[i].CopyTo(file, 20 + i * RecordSize);
        Strings.CopyTo(file, 20 + recordsBytes);
        return file;
    }
}
