using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Reads unencrypted WDC1 through WDC5 rows. Field placement follows the WDC sections of https://wowdev.wiki/DB2.
/// An encrypted section is named and its rows are not decrypted. WDC1 and WDC2 offset-map records are not decoded.
/// </summary>
public static class WdcTable
{
    private const int FieldInfoBytes = 24;
    private const int Wdc1HeaderBytes = 84;
    private const int Wdc2HeaderBytes = 72;
    private const int Wdc5HeaderBytes = 204;
    private const int Wdc2SectionBytes = 36;
    private const int Wdc3SectionBytes = 40;

    private readonly record struct Take(int Limit, string? Needle, bool Ids = false)
    {
        public static Take Show => new(DbcTable.MaxRows, null);
        public bool Searching => Needle is not null;
        public bool Full(int count) => count >= Limit;
        public bool Keep(string label, string text) =>
            Needle is null || DbcTable.Contains(label, text, Needle);
    }

    public static DbcLoad Read(string path, byte[] file, string magic) =>
        Read(path, file, magic, null, DbcTable.MaxRows);

    /// <summary>Every row, each labeled with its record id alone, for lookups between tables.</summary>
    public static DbcLoad ReadAll(string path, byte[] file, string magic) => Read(path, file, magic, new Take(int.MaxValue, null, true));

    public static DbcLoad Read(string path, byte[] file, string magic, string? query, int matchLimit)
    {
        var needle = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        return Read(path, file, magic, needle is null ? Take.Show : new Take(Math.Max(1, matchLimit), needle));
    }

    private static DbcLoad Read(string path, byte[] file, string magic, Take take)
    {
        try
        {
            return magic == "WDC1" ? ReadWdc1(path, file, take) : ReadSectioned(path, file, magic, take);
        }
        catch (Exception ex)
        {
            return new DbcLoad(false, $"{path} is {magic}. {ex.Message} No rows were decoded.", []);
        }
    }

    private static DbcLoad ReadWdc1(string path, byte[] file, Take take)
    {
        if (file.Length < Wdc1HeaderBytes)
            return Fail(path, "WDC1", $"the header is {Wdc1HeaderBytes} bytes and the file is {file.Length}.");
        var recordCount = I32(file, 4);
        var fieldCount = I32(file, 8);
        var recordSize = I32(file, 12);
        var stringBytes = I32(file, 16);
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(44));
        var idIndex = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(46));
        var totalFields = I32(file, 48);
        var idListSize = I32(file, 64);
        var storageSize = I32(file, 68);
        var commonSize = I32(file, 72);
        var palletSize = I32(file, 76);
        if (recordCount < 0 || fieldCount < 0 || recordSize < 0 || stringBytes < 0 || totalFields < 0
            || idListSize < 0 || storageSize < 0 || commonSize < 0 || palletSize < 0)
            return Fail(path, "WDC1", "a header count is negative.");
        if ((flags & 1) != 0)
            return Fail(path, "WDC1", "flag 0x01 marks offset-map records. Those rows were not decoded.");
        if (totalFields > 4096 || recordSize > 1_000_000 || recordCount > 2_000_000)
            return Fail(path, "WDC1", "a header count is outside the range this reader accepts.");

        var cursor = Wdc1HeaderBytes;
        if (!TryTake(file, ref cursor, totalFields * 4, out var fields))
            return Fail(path, "WDC1", "the field structure block does not fit.");
        var recordBytes = checked(recordCount * (long)recordSize);
        if (cursor + recordBytes + stringBytes > file.Length)
            return Fail(path, "WDC1", "the records and string block do not fit.");
        var recordAt = cursor;
        var stringAt = cursor + (int)recordBytes;
        cursor = stringAt + stringBytes;
        if (!TryTake(file, ref cursor, idListSize, out var idList))
            return Fail(path, "WDC1", "the id list does not fit.");
        var copySize = I32(file, 40);
        if (copySize < 0 || cursor + copySize > file.Length)
            return Fail(path, "WDC1", "the copy table does not fit.");
        var copyAt = cursor;
        cursor += copySize;
        if (!TryTake(file, ref cursor, storageSize, out var storage))
            return Fail(path, "WDC1", "the field storage block does not fit.");
        if (!TryTake(file, ref cursor, palletSize, out var pallet))
            return Fail(path, "WDC1", "the pallet block does not fit.");
        if (!TryTake(file, ref cursor, commonSize, out var common))
            return Fail(path, "WDC1", "the common-data block does not fit.");
        if (storage.Length % FieldInfoBytes != 0)
            return Fail(path, "WDC1", $"field storage is {storage.Length} bytes. Each field storage record is {FieldInfoBytes} bytes.");

        var layout = new Layout(fields, storage, pallet, common, recordSize, flags, idIndex, stringStyle: false);
        if (!layout.TryBind(out var layoutError))
            return Fail(path, "WDC1", layoutError);
        var rows = new List<(string, string)>();
        var ids = new Dictionary<uint, string>();
        var scan = take.Searching ? recordCount : Math.Min(recordCount, take.Limit);
        for (var record = 0; record < scan && !take.Full(rows.Count); record++)
        {
            var slice = file.AsSpan(recordAt + record * recordSize, recordSize);
            if (!layout.TryRow(slice, file, stringAt, stringBytes, IdAt(idList, record), record, 0, recordCount, recordSize, 0, 0, out var id, out var text, out var rowError))
                return Fail(path, "WDC1", rowError);
            var label = take.Ids ? id.ToString(CultureInfo.InvariantCulture) : $"Record {record}";
            if (!take.Keep(label, text))
                continue;
            rows.Add((label, text));
            ids.TryAdd(id, text);
        }
        AppendCopies(file, copyAt, copySize / 8, ids, rows, take);
        var message = $"{Path.GetFileName(path)} is WDC1, {recordCount} records, {recordSize}-byte rows.";
        if ((flags & 4) != 0)
            message += " Record ids come from the id list.";
        if (!take.Searching)
        {
            if (recordCount > scan)
                message += $" The first {scan} records are shown.";
        }
        else
            message += DbcTable.MatchNote(rows.Count, take.Needle!, take.Limit);
        return new DbcLoad(true, message, rows);
    }

    private static DbcLoad ReadSectioned(string path, byte[] file, string magic, Take take)
    {
        var headerBytes = magic == "WDC5" ? Wdc5HeaderBytes : Wdc2HeaderBytes;
        if (file.Length < headerBytes)
            return Fail(path, magic, $"the header is {headerBytes} bytes and the file is {file.Length}.");
        var cursor = 4;
        var schema = "";
        if (magic == "WDC5")
        {
            schema = Clean(Encoding.ASCII.GetString(file, 8, 128));
            cursor = 136;
        }
        var recordCount = I32(file, cursor);
        var recordSize = I32(file, cursor + 8);
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(cursor + 36));
        var idIndex = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(cursor + 38));
        var totalFields = I32(file, cursor + 40);
        var storageSize = I32(file, cursor + 52);
        var commonSize = I32(file, cursor + 56);
        var palletSize = I32(file, cursor + 60);
        var sectionCount = I32(file, cursor + 64);
        if (recordCount < 0 || recordSize < 0 || totalFields < 0 || storageSize < 0 || commonSize < 0 || palletSize < 0 || sectionCount < 0)
            return Fail(path, magic, "a header count is negative.");
        if (sectionCount is 0 or > 64 || totalFields > 4096 || recordSize > 1_000_000)
            return Fail(path, magic, "a header count is outside the range this reader accepts.");

        var sectionBytes = magic == "WDC2" ? Wdc2SectionBytes : Wdc3SectionBytes;
        cursor = headerBytes;
        if (!TryTake(file, ref cursor, sectionCount * sectionBytes, out var sectionBlock))
            return Fail(path, magic, "the section headers do not fit.");
        if (!TryTake(file, ref cursor, totalFields * 4, out var fields))
            return Fail(path, magic, "the field structure block does not fit.");
        if (!TryTake(file, ref cursor, storageSize, out var storage))
            return Fail(path, magic, "the field storage block does not fit.");
        if (storage.Length % FieldInfoBytes != 0)
            return Fail(path, magic, $"field storage is {storage.Length} bytes. Each field storage record is {FieldInfoBytes} bytes.");
        if (!TryTake(file, ref cursor, palletSize, out var pallet))
            return Fail(path, magic, "the pallet block does not fit.");
        if (!TryTake(file, ref cursor, commonSize, out var common))
            return Fail(path, magic, "the common-data block does not fit.");

        var sections = new Section[sectionCount];
        for (var i = 0; i < sectionCount; i++)
        {
            var at = i * sectionBytes;
            sections[i] = new Section(
                BinaryPrimitives.ReadUInt64LittleEndian(sectionBlock.AsSpan(at)),
                I32(sectionBlock, at + 8),
                I32(sectionBlock, at + 12),
                I32(sectionBlock, at + 16),
                magic == "WDC2" ? I32(sectionBlock, at + 20) : 0,
                magic == "WDC2" ? I32(sectionBlock, at + 24) : I32(sectionBlock, at + 20),
                I32(sectionBlock, magic == "WDC2" ? at + 28 : at + 24),
                magic == "WDC2" ? I32(sectionBlock, at + 32) : I32(sectionBlock, at + 28),
                magic == "WDC2" ? 0 : I32(sectionBlock, at + 32),
                magic == "WDC2" ? 0 : I32(sectionBlock, at + 36));
            if (sections[i].RecordCount < 0 || sections[i].StringBytes < 0 || sections[i].IdListSize < 0 || sections[i].CopyBytes < 0
                || sections[i].Relationship < 0 || sections[i].OffsetMapCount < 0 || sections[i].CopyCount < 0)
                return Fail(path, magic, $"section {i} has a negative count.");
            // An encrypted section whose bytes arrived decrypted (its TACT key was known) reads like any other;
            // one that stayed encrypted was filled with zeros and is skipped below.
            if (sections[i].Tact != 0 && Decrypted(file, sections[i], recordSize))
                sections[i] = sections[i] with { Tact = 0 };
        }

        var layout = new Layout(fields, storage, pallet, common, recordSize, flags, idIndex, stringStyle: true);
        if ((flags & 1) == 0 && !layout.TryBind(out var layoutError))
            return Fail(path, magic, layoutError);

        var rows = new List<(string, string)>();
        var notes = new List<string>();
        if (schema.Length > 0)
            notes.Add($"Schema text: {schema}.");
        var encrypted = 0;
        foreach (var section in sections)
        {
            if (section.Tact != 0)
            {
                encrypted++;
                notes.Add($"A section uses tact key {section.Tact:x16}. Those records were not decrypted.");
                continue;
            }
            if ((flags & 1) != 0)
            {
                if (magic == "WDC2")
                    return Fail(path, magic, "flag 0x01 marks offset-map records. WDC2 offset-map rows were not decoded.");
                if (!AppendOffsetRows(path, file, magic, section, flags, rows, take, out var offsetError))
                    return Fail(path, magic, offsetError);
                continue;
            }
            if (!AppendFixedRows(file, section, sections, layout, recordSize, rows, take, out var fixedError))
                return Fail(path, magic, fixedError);
        }
        var message = $"{Path.GetFileName(path)} is {magic}, {recordCount} records, {sectionCount} section(s), {recordSize}-byte rows.";
        if (notes.Count > 0)
            message += " " + string.Join(" ", notes);
        if (rows.Count == 0 && encrypted > 0)
            return Fail(path, magic, $"{encrypted} section(s) are encrypted and were not decrypted.");
        if (rows.Count == 0 && !take.Searching)
            return Fail(path, magic, "no records were present.");
        if (!take.Searching)
        {
            if (rows.Count == DbcTable.MaxRows)
                message += $" The first {DbcTable.MaxRows} records are shown.";
        }
        else
            message += DbcTable.MatchNote(rows.Count, take.Needle!, take.Limit);
        return new DbcLoad(true, message, rows);
    }

    private static bool AppendFixedRows(byte[] file, Section section, Section[] sections, Layout layout, int recordSize, List<(string, string)> rows, Take take, out string error)
    {
        error = "";
        var recordBytes = (long)section.RecordCount * recordSize;
        if (section.FileOffset < 0 || recordBytes > int.MaxValue || section.FileOffset + recordBytes + section.StringBytes > file.Length)
        {
            error = "a section's records and string block do not fit in the file.";
            return false;
        }
        var stringAt = section.FileOffset + (int)recordBytes;
        if (section.FileOffset + recordBytes + section.StringBytes + section.IdListSize > file.Length)
        {
            error = "a section's id list does not fit in the file.";
            return false;
        }
        var idList = file.AsSpan(stringAt + section.StringBytes, section.IdListSize).ToArray();
        var recordsBefore = 0;
        var stringsBefore = 0;
        var recordsAfter = 0;
        var seen = false;
        foreach (var other in sections)
        {
            if (other.Tact != 0)
                continue;
            if (other.FileOffset == section.FileOffset && other.RecordCount == section.RecordCount && !seen)
            {
                seen = true;
                continue;
            }
            if (!seen)
            {
                recordsBefore += other.RecordCount * recordSize;
                stringsBefore += other.StringBytes;
            }
            else
                recordsAfter += other.RecordCount * recordSize;
        }
        var totalRecords = recordsBefore + (int)recordBytes + recordsAfter;
        var copyCount = section.CopyBytes > 0 ? section.CopyBytes / 8 : section.CopyCount;
        var copyAt = stringAt + section.StringBytes + section.IdListSize;
        if (copyCount > 0 && (copyAt < 0 || copyAt + (long)copyCount * 8 > file.Length))
        {
            error = "a section's copy table does not fit in the file.";
            return false;
        }
        // ReadAll adds the parent id from the relationship map as the last field (ItemDisplayInfoMaterialRes, NpcModelItemSlotDisplayInfo).
        var parents = new Dictionary<int, uint>();
        var relationAt = copyAt + copyCount * 8 + section.OffsetMapCount * 6;
        if (take.Ids && section.Relationship >= 12 && relationAt + (long)section.Relationship <= file.Length)
        {
            var entries = I32(file, relationAt);
            for (var i = 0; i < entries && relationAt + 12 + i * 8 + 8 <= file.Length; i++)
                parents[I32(file, relationAt + 12 + i * 8 + 4)] = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(relationAt + 12 + i * 8));
        }
        var ids = new Dictionary<uint, string>();
        var scan = take.Searching ? section.RecordCount : Math.Min(section.RecordCount, take.Limit - rows.Count);
        for (var record = 0; record < scan && !take.Full(rows.Count); record++)
        {
            var slice = file.AsSpan(section.FileOffset + record * recordSize, recordSize);
            if (!layout.TryRow(slice, file, stringAt, section.StringBytes, IdAt(idList, record), record, recordsBefore, section.RecordCount, recordSize, stringsBefore, totalRecords, out var id, out var text, out error))
                return false;
            var label = take.Ids ? id.ToString(CultureInfo.InvariantCulture) : take.Searching ? $"Record {record}" : $"Record {rows.Count}";
            if (parents.TryGetValue(record, out var parent))
                text += " | " + parent.ToString(CultureInfo.InvariantCulture);
            if (!take.Keep(label, text))
                continue;
            rows.Add((label, text));
            ids.TryAdd(id, text);
        }
        if (!take.Full(rows.Count) && copyCount > 0)
            AppendCopies(file, copyAt, copyCount, ids, rows, take);
        return true;
    }

    private static bool AppendOffsetRows(string path, byte[] file, string magic, Section section, ushort flags, List<(string, string)> rows, Take take, out string error)
    {
        error = "";
        if (section.OffsetMapCount == 0)
        {
            error = "flag 0x01 marks offset-map records, and the section's offset-map count is 0. No rows were decoded.";
            return false;
        }
        var mapAt = section.OffsetRecordsEnd + section.IdListSize + section.CopyCount * 8;
        var mapBytes = section.OffsetMapCount * 6;
        if (section.OffsetRecordsEnd < 0 || mapAt < 0 || mapAt + (long)mapBytes > file.Length)
        {
            error = "the offset map does not fit in the file. No rows were decoded.";
            return false;
        }
        var idAt = (flags & 2) != 0
            ? mapAt + mapBytes
            : mapAt + mapBytes + section.Relationship;
        if (idAt < 0 || idAt + (long)section.OffsetMapCount * 4 > file.Length)
        {
            error = "the offset-map id list does not fit in the file. No rows were decoded.";
            return false;
        }
        var fit = 0;
        for (var i = 0; i < section.OffsetMapCount && !take.Full(rows.Count); i++)
        {
            var offset = I32(file, mapAt + i * 6);
            var size = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(mapAt + i * 6 + 4));
            var id = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(idAt + i * 4));
            if (offset == 0 || size == 0)
                continue;
            if (offset < 0 || offset + (long)size > file.Length)
            {
                error = $"offset-map record {id} points at {offset} for {size} bytes, which does not fit in {path}. No rows were decoded.";
                return false;
            }
            fit++;
            var label = take.Ids ? id.ToString(CultureInfo.InvariantCulture) : $"Id {id}";
            // ReadAll: the record's leading strings, empty ones kept, so a column can be picked by position
            // (ItemSparse: Description, Display3, Display2, Display1, Display).
            var text = take.Ids ? string.Join(" | ", LeadingStrings(file.AsSpan(offset, size), 5)) : DescribeRecord(file.AsSpan(offset, size));
            if (!take.Keep(label, text))
                continue;
            rows.Add((label, text));
        }
        if (fit == 0)
        {
            error = $"{magic} offset map has no record with a non-zero offset. No rows were decoded.";
            return false;
        }
        return true;
    }

    private static void AppendCopies(byte[] file, int copyAt, int copyCount, Dictionary<uint, string> ids, List<(string, string)> rows, Take take)
    {
        for (var i = 0; i < copyCount && !take.Full(rows.Count); i++)
        {
            var at = copyAt + i * 8;
            if (at < 0 || at + 8 > file.Length)
                return;
            var target = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at));
            var source = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4));
            if (!ids.TryGetValue(source, out var text))
                continue;
            var label = take.Ids ? target.ToString(CultureInfo.InvariantCulture) : $"Copy {target} of {source}";
            if (!take.Keep(label, text))
                continue;
            rows.Add((label, text));
        }
    }

    private static List<string> LeadingStrings(ReadOnlySpan<byte> data, int count)
    {
        var found = new List<string>();
        var at = 0;
        while (found.Count < count && at < data.Length)
        {
            var end = data[at..].IndexOf((byte)0);
            if (end < 0)
                end = data.Length - at;
            found.Add(Encoding.UTF8.GetString(data.Slice(at, end)).Replace("|", "/"));
            at += end + 1;
        }
        return found;
    }

    private static string DescribeRecord(ReadOnlySpan<byte> record)
    {
        var parts = new List<string>();
        var text = new StringBuilder();
        foreach (var b in record)
        {
            if (b == 0)
            {
                if (text.Length > 0)
                {
                    parts.Add(text.ToString());
                    text.Clear();
                }
                continue;
            }
            if (b is >= 32 and <= 126)
                text.Append((char)b);
            else if (text.Length > 0)
            {
                parts.Add(text.ToString());
                text.Clear();
            }
        }
        if (text.Length > 0)
            parts.Add(text.ToString());
        if (parts.Count > 0)
            return string.Join(" | ", parts);
        var hex = Convert.ToHexString(record[..Math.Min(record.Length, 24)]);
        return record.Length > 24 ? hex + "…" : hex;
    }

    private static uint IdAt(byte[] idList, int record)
    {
        var at = record * 4;
        return at >= 0 && at + 4 <= idList.Length
            ? BinaryPrimitives.ReadUInt32LittleEndian(idList.AsSpan(at))
            : 0;
    }

    private static bool TryTake(byte[] file, ref int cursor, int size, out byte[] block)
    {
        block = [];
        if (size < 0 || cursor < 0 || (long)cursor + size > file.Length)
            return false;
        block = file.AsSpan(cursor, size).ToArray();
        cursor += size;
        return true;
    }

    private static int I32(byte[] file, int offset) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset));

    private static string Clean(string text)
    {
        var end = text.IndexOf('\0');
        if (end >= 0)
            text = text[..end];
        return text.Trim();
    }

    private static DbcLoad Fail(string path, string magic, string reason) =>
        new(false, $"{path} is {magic}. {reason} No rows were decoded.", []);

    private static bool Decrypted(byte[] file, Section section, int recordSize)
    {
        var length = Math.Min((long)section.RecordCount * recordSize, file.Length - (long)section.FileOffset);
        return section.FileOffset >= 0 && length > 0 && file.AsSpan(section.FileOffset, (int)length).ContainsAnyExcept((byte)0);
    }

    private readonly record struct Section(
        ulong Tact,
        int FileOffset,
        int RecordCount,
        int StringBytes,
        int CopyBytes,
        int OffsetRecordsEnd,
        int IdListSize,
        int Relationship,
        int OffsetMapCount,
        int CopyCount);

    private sealed class Layout
    {
        private readonly byte[] _fields;
        private readonly byte[] _storage;
        private readonly byte[] _pallet;
        private readonly byte[] _common;
        private readonly int _recordSize;
        private readonly ushort _flags;
        private readonly ushort _idIndex;
        private readonly bool _stringStyle;
        private readonly List<Field> _decoded = [];

        public Layout(byte[] fields, byte[] storage, byte[] pallet, byte[] common, int recordSize, ushort flags, ushort idIndex, bool stringStyle)
        {
            _fields = fields;
            _storage = storage;
            _pallet = pallet;
            _common = common;
            _recordSize = recordSize;
            _flags = flags;
            _idIndex = idIndex;
            _stringStyle = stringStyle;
        }

        public bool TryBind(out string error)
        {
            error = "";
            var count = _storage.Length / FieldInfoBytes;
            var palletUsed = 0;
            var commonUsed = 0;
            for (var i = 0; i < count; i++)
            {
                var at = i * FieldInfoBytes;
                var offsetBits = BinaryPrimitives.ReadUInt16LittleEndian(_storage.AsSpan(at));
                var sizeBits = BinaryPrimitives.ReadUInt16LittleEndian(_storage.AsSpan(at + 2));
                var additional = BinaryPrimitives.ReadInt32LittleEndian(_storage.AsSpan(at + 4));
                var storageType = BinaryPrimitives.ReadUInt32LittleEndian(_storage.AsSpan(at + 8));
                var extra0 = BinaryPrimitives.ReadUInt32LittleEndian(_storage.AsSpan(at + 12));
                var extra2 = BinaryPrimitives.ReadUInt32LittleEndian(_storage.AsSpan(at + 20));
                if (additional < 0)
                {
                    error = $"field {i} has a negative additional-data size.";
                    return false;
                }
                var field = new Field(i, storageType, offsetBits, sizeBits, extra0, extra2, 0, 0);
                if (storageType is 3 or 4)
                {
                    field = field with { Block = palletUsed };
                    palletUsed += additional;
                }
                else if (storageType == 2)
                {
                    field = field with { Block = commonUsed };
                    commonUsed += additional;
                }
                _decoded.Add(field);
            }
            if (palletUsed != _pallet.Length || commonUsed != _common.Length)
            {
                error = $"pallet data is {_pallet.Length} bytes and common data is {_common.Length} bytes. Field storage accounts for {palletUsed} pallet bytes and {commonUsed} common bytes.";
                return false;
            }
            if (_decoded.Count == 0 && _fields.Length >= 4)
            {
                for (var i = 0; i < _fields.Length / 4; i++)
                    _decoded.Add(new Field(i, 0, 0, 0, 0, 0, 0, 0));
            }
            return true;
        }

        public bool TryRow(
            ReadOnlySpan<byte> record,
            byte[] file,
            int stringAt,
            int stringBytes,
            uint listedId,
            int recordIndex,
            int recordsBefore,
            int sectionRecords,
            int recordSize,
            int stringsBefore,
            int totalRecordBytes,
            out uint id,
            out string text,
            out string error)
        {
            id = (_flags & 4) != 0 ? listedId : 0;
            var cells = new string[_decoded.Count];
            for (var i = 0; i < _decoded.Count; i++)
            {
                if (_decoded[i].Storage is 2)
                    continue;
                if (!Cell(record, file, stringAt, stringBytes, _decoded[i], recordIndex, recordsBefore, sectionRecords, recordSize, stringsBefore, totalRecordBytes, id, out cells[i], out error))
                {
                    text = "";
                    return false;
                }
                if ((_flags & 4) == 0 && i == _idIndex && uint.TryParse(cells[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    id = parsed;
            }
            for (var i = 0; i < _decoded.Count; i++)
            {
                if (_decoded[i].Storage != 2)
                    continue;
                cells[i] = CommonCell(_decoded[i], id);
            }
            text = cells.Length == 0 ? DescribeRecord(record) : string.Join(" | ", cells);
            error = "";
            return true;
        }

        private bool Cell(
            ReadOnlySpan<byte> record,
            byte[] file,
            int stringAt,
            int stringBytes,
            Field field,
            int recordIndex,
            int recordsBefore,
            int sectionRecords,
            int recordSize,
            int stringsBefore,
            int totalRecordBytes,
            uint id,
            out string text,
            out string error)
        {
            text = "";
            error = "";
            if (field.Storage is 0)
                return PlainCell(record, file, stringAt, stringBytes, field, recordIndex, recordsBefore, recordSize, stringsBefore, totalRecordBytes, out text, out error);
            if (field.Storage is 1 or 5)
            {
                if (!Bits(record, field.OffsetBits, field.SizeBits, out var value, out error))
                    return false;
                if (field.Storage == 5 || (field.Extra2 & 1) != 0)
                    value = Sign(value, field.SizeBits);
                text = field.Storage == 5 || (field.Extra2 & 1) != 0
                    ? unchecked((long)value).ToString(CultureInfo.InvariantCulture)
                    : value.ToString(CultureInfo.InvariantCulture);
                return true;
            }
            if (field.Storage is 3 or 4)
            {
                if (!Bits(record, field.OffsetBits, field.SizeBits, out var index, out error))
                    return false;
                var width = field.Storage == 4 ? (int)field.Extra2 : 1;
                if (width <= 0)
                {
                    error = $"field {field.Index} is an indexed array with count {width}.";
                    return false;
                }
                var parts = new string[width];
                for (var n = 0; n < width; n++)
                {
                    var at = field.Block + ((int)index * width + n) * 4;
                    if (at < 0 || at + 4 > _pallet.Length)
                    {
                        error = $"field {field.Index} pallet index {index} does not fit in the {_pallet.Length}-byte pallet.";
                        return false;
                    }
                    parts[n] = BinaryPrimitives.ReadUInt32LittleEndian(_pallet.AsSpan(at)).ToString(CultureInfo.InvariantCulture);
                }
                text = string.Join(",", parts);
                return true;
            }
            error = $"field {field.Index} uses storage type {field.Storage}. That storage type was not decoded.";
            return false;
        }

        private bool PlainCell(
            ReadOnlySpan<byte> record,
            byte[] file,
            int stringAt,
            int stringBytes,
            Field field,
            int recordIndex,
            int recordsBefore,
            int recordSize,
            int stringsBefore,
            int totalRecordBytes,
            out string text,
            out string error)
        {
            text = "";
            error = "";
            var position = field.OffsetBits / 8;
            var byteSize = field.SizeBits / 8;
            var arrayLength = 1;
            if (field.Index * 4 + 4 <= _fields.Length)
            {
                var sizeWord = BinaryPrimitives.ReadInt16LittleEndian(_fields.AsSpan(field.Index * 4));
                position = BinaryPrimitives.ReadUInt16LittleEndian(_fields.AsSpan(field.Index * 4 + 2));
                if (sizeWord >= 32 || (32 - sizeWord) % 8 != 0)
                {
                    error = $"field {field.Index} has field-structure size {sizeWord}, which is not an 8-bit multiple this reader shows.";
                    return false;
                }
                byteSize = (32 - sizeWord) / 8;
                if (byteSize is not (1 or 2 or 4 or 8))
                {
                    error = $"field {field.Index} is {byteSize} bytes. This reader shows 1, 2, 4, and 8 byte fields.";
                    return false;
                }
                var elementBits = byteSize * 8;
                if (field.SizeBits > elementBits && field.SizeBits % elementBits == 0)
                    arrayLength = field.SizeBits / elementBits;
            }
            else if (byteSize is not (1 or 2 or 4 or 8))
            {
                error = $"field {field.Index} is {field.SizeBits} bits and has no field structure.";
                return false;
            }
            var parts = new string[arrayLength];
            for (var n = 0; n < arrayLength; n++)
            {
                var at = position + n * byteSize;
                if (at < 0 || at + byteSize > record.Length)
                {
                    error = $"field {field.Index} at byte {at} does not fit in the {record.Length}-byte record.";
                    return false;
                }
                var raw = ReadInt(record, at, byteSize);
                parts[n] = byteSize == 4
                    ? StringOrNumber(file, stringAt, stringBytes, raw, recordIndex, recordsBefore, recordSize, position + n * byteSize, stringsBefore, totalRecordBytes)
                    : raw.ToString(CultureInfo.InvariantCulture);
            }
            text = string.Join(",", parts);
            return true;
        }

        private string StringOrNumber(byte[] file, int stringAt, int stringBytes, ulong raw, int recordIndex, int recordsBefore, int recordSize, int fieldAt, int stringsBefore, int totalRecordBytes)
        {
            var value = (uint)raw;
            if (stringBytes <= 0 || value > int.MaxValue)
                return value.ToString(CultureInfo.InvariantCulture);
            var relative = _stringStyle
                ? recordsBefore + recordIndex * recordSize + fieldAt + (int)value - totalRecordBytes - stringsBefore
                : (int)value;
            if (relative < 0 || relative >= stringBytes)
                return value.ToString(CultureInfo.InvariantCulture);
            var at = stringAt + relative;
            var end = stringAt + stringBytes;
            var text = new StringBuilder();
            while (at < end && at < file.Length && file[at] != 0)
            {
                var b = file[at++];
                if (b < 32 || b > 126)
                    return value.ToString(CultureInfo.InvariantCulture);
                text.Append((char)b);
            }
            return text.Length == 0 ? value.ToString(CultureInfo.InvariantCulture) : text.ToString();
        }

        private string CommonCell(Field field, uint id)
        {
            var at = field.Block;
            var end = NextCommon(field.Index);
            while (at + 8 <= end && at + 8 <= _common.Length)
            {
                var row = BinaryPrimitives.ReadUInt32LittleEndian(_common.AsSpan(at));
                var value = BinaryPrimitives.ReadUInt32LittleEndian(_common.AsSpan(at + 4));
                if (row == id)
                    return value.ToString(CultureInfo.InvariantCulture);
                at += 8;
            }
            return field.Extra0.ToString(CultureInfo.InvariantCulture);
        }

        private int NextCommon(int index)
        {
            for (var i = index + 1; i < _decoded.Count; i++)
            {
                if (_decoded[i].Storage == 2)
                    return _decoded[i].Block;
            }
            return _common.Length;
        }

        private static ulong ReadInt(ReadOnlySpan<byte> record, int at, int byteSize)
        {
            return byteSize switch
            {
                1 => record[at],
                2 => BinaryPrimitives.ReadUInt16LittleEndian(record[at..]),
                4 => BinaryPrimitives.ReadUInt32LittleEndian(record[at..]),
                _ => BinaryPrimitives.ReadUInt64LittleEndian(record[at..])
            };
        }

        private static bool Bits(ReadOnlySpan<byte> record, int offsetBits, int sizeBits, out ulong value, out string error)
        {
            value = 0;
            if (sizeBits is <= 0 or > 64)
            {
                error = $"a bitpacked field is {sizeBits} bits. This reader shows 1 through 64 bits.";
                return false;
            }
            var start = offsetBits / 8;
            var shift = offsetBits & 7;
            var count = (sizeBits + shift + 7) / 8;
            if (start < 0 || start + count > record.Length)
            {
                error = $"a bitpacked field at bit {offsetBits} does not fit in the {record.Length}-byte record.";
                return false;
            }
            ulong raw = 0;
            for (var i = 0; i < count; i++)
                raw |= (ulong)record[start + i] << (8 * i);
            raw >>= shift;
            value = sizeBits == 64 ? raw : raw & ((1UL << sizeBits) - 1);
            error = "";
            return true;
        }

        private static ulong Sign(ulong value, int sizeBits)
        {
            if (sizeBits is <= 0 or >= 64)
                return value;
            var sign = 1UL << (sizeBits - 1);
            if ((value & sign) == 0)
                return value;
            var mask = sizeBits == 64 ? ulong.MaxValue : (1UL << sizeBits) - 1;
            return value | ~mask;
        }
    }

    private readonly record struct Field(int Index, uint Storage, int OffsetBits, int SizeBits, uint Extra0, uint Extra2, int Block, int Unused);
}
