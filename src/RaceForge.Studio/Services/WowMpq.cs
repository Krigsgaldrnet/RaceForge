using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ICSharpCode.SharpZipLib.BZip2;

namespace RaceForge.Studio.Services;

/// <summary>
/// Reads one MPQ archive the way the WoW client does (formats 1 to 4, which carry the hash and block tables WoW uses,
/// including the high-block table of archives over 4 GB). Files are found by name through the hash table, so a name
/// that is in no listfile still opens. Compressed sectors use zlib or bzip2, the two WoW uses; encrypted files are
/// decrypted. Archives are only read, never written.
/// </summary>
public sealed class WowMpq : IDisposable
{
    private const uint Empty = 0xFFFF_FFFF;
    private const uint Deleted = 0xFFFF_FFFE;
    private const uint FlagImplode = 0x100;
    private const uint FlagCompress = 0x200;
    private const uint FlagEncrypted = 0x10000;
    private const uint FlagFixKey = 0x20000;
    private const uint FlagSingleUnit = 0x0100_0000;
    private const uint FlagDeleteMarker = 0x0200_0000;
    private const uint FlagSectorCrc = 0x0400_0000;
    private const uint FlagExists = 0x8000_0000;

    private static readonly uint[] Crypt = BuildCrypt();

    private readonly FileStream _stream;
    private readonly long _base;
    private readonly int _sectorSize;
    private readonly uint[] _hash; // four uints per entry: name1, name2, locale|platform, block
    private readonly (long Offset, uint Packed, uint Size, uint Flags)[] _blocks;

    public string Path { get; }

    private WowMpq(string path, FileStream stream, long start, int sectorSize, uint[] hash, (long, uint, uint, uint)[] blocks)
    {
        Path = path;
        _stream = stream;
        _base = start;
        _sectorSize = sectorSize;
        _hash = hash;
        _blocks = blocks;
    }

    /// <summary>Opens an archive, or returns null with the reason.</summary>
    public static WowMpq? Open(string path, out string error)
    {
        error = "";
        FileStream? stream = null;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
            var header = new byte[64];
            long start = -1;
            for (long at = 0; at + 32 <= stream.Length && at < 1L << 30; at += 512)
            {
                Read(stream, at, header, 64);
                var signature = BinaryPrimitives.ReadUInt32LittleEndian(header);
                if (signature == 0x1A51504D) // MPQ\x1A
                {
                    start = at;
                    break;
                }
                if (signature == 0x1B51504D) // MPQ\x1B: user data first, its header names where the archive starts
                {
                    var next = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
                    Read(stream, at + next, header, 64);
                    if (BinaryPrimitives.ReadUInt32LittleEndian(header) == 0x1A51504D)
                    {
                        start = at + next;
                        break;
                    }
                }
            }
            if (start < 0)
            {
                error = "it is not an MPQ archive";
                stream.Dispose();
                return null;
            }
            var version = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(12));
            var sectorShift = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(14));
            long hashAt = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16));
            long blockAt = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(20));
            var hashCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(24));
            var blockCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(28));
            long highBlockAt = 0;
            if (version >= 1)
            {
                highBlockAt = (long)BinaryPrimitives.ReadUInt64LittleEndian(header.AsSpan(32));
                hashAt |= (long)BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(40)) << 32;
                blockAt |= (long)BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(42)) << 32;
            }
            if (hashCount <= 0 || hashCount > 1 << 24 || (hashCount & (hashCount - 1)) != 0 || blockCount < 0 || blockCount > 1 << 24)
            {
                error = "its hash or block table is missing or not a size the client reads";
                stream.Dispose();
                return null;
            }
            var hash = ReadTable(stream, start + hashAt, hashCount * 4, HashString("(hash table)", 3));
            var rawBlocks = ReadTable(stream, start + blockAt, blockCount * 4, HashString("(block table)", 3));
            var high = new ushort[blockCount];
            if (highBlockAt != 0 && blockCount > 0)
            {
                var bytes = new byte[blockCount * 2];
                Read(stream, start + highBlockAt, bytes, bytes.Length);
                for (var i = 0; i < blockCount; i++)
                    high[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2));
            }
            var blocks = new (long, uint, uint, uint)[blockCount];
            for (var i = 0; i < blockCount; i++)
                blocks[i] = (rawBlocks[i * 4] | ((long)high[i] << 32), rawBlocks[i * 4 + 1], rawBlocks[i * 4 + 2], rawBlocks[i * 4 + 3]);
            return new WowMpq(path, stream, start, 512 << sectorShift, hash, blocks);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            stream?.Dispose();
            error = ex.Message;
            return null;
        }
    }

    /// <summary>What this archive says about a name: holds it, deletes it (a patch can remove a file), or does not know it.</summary>
    public enum Presence { Absent, Present, DeletedHere }

    public Presence Find(string name) => Locate(new NameHash(name), out _);

    /// <summary>Looks up a name hashed once, for checking one name against many archives.</summary>
    public Presence Find(in NameHash name) => Locate(name, out _);

    /// <summary>A name's three MPQ hashes, which are the same in every archive.</summary>
    public readonly struct NameHash(string name)
    {
        public readonly uint Index = HashString(name, 0);
        public readonly uint A = HashString(name, 1);
        public readonly uint B = HashString(name, 2);
    }

    /// <summary>The file's bytes, or null when this archive does not hold it.</summary>
    public byte[]? Read(string name)
    {
        if (Locate(new NameHash(name), out var block) != Presence.Present)
            return null;
        var (offset, packed, size, flags) = _blocks[block];
        var at = _base + offset;
        uint key = 0;
        if ((flags & FlagEncrypted) != 0)
        {
            var slash = name.LastIndexOfAny(['\\', '/']);
            key = HashString(name[(slash + 1)..], 3);
            if ((flags & FlagFixKey) != 0)
                key = (key + (uint)offset) ^ size;
        }
        lock (_stream)
        {
            if ((flags & FlagSingleUnit) != 0 || (flags & (FlagCompress | FlagImplode)) == 0 && size <= _sectorSize)
            {
                var data = new byte[(flags & FlagSingleUnit) != 0 ? packed : size];
                Read(_stream, at, data, data.Length);
                if (key != 0)
                    DecryptBytes(data, key);
                return packed < size && (flags & (FlagCompress | FlagImplode)) != 0 ? Inflate(data, (int)size, flags) : data;
            }
            var sectors = (int)((size + _sectorSize - 1) / _sectorSize);
            var output = new byte[size];
            if ((flags & (FlagCompress | FlagImplode)) == 0)
            {
                // Stored sectors sit one after another.
                Read(_stream, at, output, (int)size);
                if (key != 0)
                    for (var s = 0; s < sectors; s++)
                        DecryptBytes(output.AsSpan(s * _sectorSize, Math.Min(_sectorSize, (int)size - s * _sectorSize)), key + (uint)s);
                return output;
            }
            var tableCount = sectors + 1 + ((flags & FlagSectorCrc) != 0 ? 1 : 0);
            var table = new byte[tableCount * 4];
            Read(_stream, at, table, table.Length);
            if (key != 0)
                DecryptBytes(table, key - 1);
            for (var s = 0; s < sectors; s++)
            {
                var from = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(s * 4));
                var to = BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(s * 4 + 4));
                var expected = Math.Min(_sectorSize, (int)size - s * _sectorSize);
                if (to < from || to - from > _sectorSize + 64)
                    throw new InvalidDataException($"{name}: sector {s} has a broken offset table.");
                var sector = new byte[to - from];
                Read(_stream, at + from, sector, sector.Length);
                if (key != 0)
                    DecryptBytes(sector, key + (uint)s);
                var plain = sector.Length < expected ? Inflate(sector, expected, flags) : sector;
                plain.AsSpan(0, Math.Min(expected, plain.Length)).CopyTo(output.AsSpan(s * _sectorSize));
            }
            return output;
        }
    }

    /// <summary>The names in the archive's own (listfile), when it has one.</summary>
    public IEnumerable<string> ListFile()
    {
        byte[]? bytes;
        try
        {
            bytes = Read("(listfile)");
        }
        catch (InvalidDataException)
        {
            yield break;
        }
        if (bytes is null)
            yield break;
        foreach (var line in Encoding.UTF8.GetString(bytes).Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (line.Length > 0 && line[0] != '(')
                yield return line;
    }

    private Presence Locate(in NameHash name, out int block)
    {
        block = -1;
        var mask = _hash.Length / 4 - 1;
        var start = name.Index & (uint)mask;
        var a = name.A;
        var b = name.B;
        var found = -1;
        for (var i = start; ;)
        {
            var at = (int)i * 4;
            var index = _hash[at + 3];
            if (index == Empty)
                break;
            if (index != Deleted && _hash[at] == a && _hash[at + 1] == b && index < _blocks.Length)
            {
                // The neutral locale (0, which is also enUS) wins over a localized copy.
                if (found < 0 || (_hash[at + 2] & 0xFFFF) == 0)
                    found = (int)index;
            }
            i = (i + 1) & (uint)mask;
            if (i == start)
                break;
        }
        if (found < 0)
            return Presence.Absent;
        var flags = _blocks[found].Flags;
        if ((flags & FlagDeleteMarker) != 0)
            return Presence.DeletedHere;
        if ((flags & FlagExists) == 0)
            return Presence.Absent;
        block = found;
        return Presence.Present;
    }

    private static byte[] Inflate(byte[] data, int size, uint flags)
    {
        if ((flags & FlagImplode) != 0 && (flags & FlagCompress) == 0)
            throw new InvalidDataException("This file uses PKWARE implode, which this reader does not decode.");
        var mask = data[0];
        var body = new MemoryStream(data, 1, data.Length - 1);
        Stream decoder = mask switch
        {
            0x02 => new ZLibStream(body, CompressionMode.Decompress),
            0x10 => new BZip2InputStream(body),
            _ => throw new InvalidDataException($"Compression 0x{mask:X2} is not one WoW uses for models and textures; this reader does not decode it."),
        };
        using (decoder)
        {
            var output = new byte[size];
            var done = 0;
            int read;
            while (done < size && (read = decoder.Read(output, done, size - done)) > 0)
                done += read;
            return output;
        }
    }

    private static uint[] ReadTable(FileStream stream, long at, int count, uint key)
    {
        var bytes = new byte[count * 4];
        Read(stream, at, bytes, bytes.Length);
        DecryptBytes(bytes, key);
        var table = new uint[count];
        for (var i = 0; i < count; i++)
            table[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
        return table;
    }

    private static void Read(FileStream stream, long at, byte[] into, int count)
    {
        if (at < 0 || at + count > stream.Length)
            throw new InvalidDataException("A table or file reaches past the end of the archive.");
        stream.Position = at;
        stream.ReadExactly(into, 0, count);
    }

    private static void DecryptBytes(Span<byte> data, uint key)
    {
        uint seed = 0xEEEE_EEEE;
        for (var i = 0; i + 4 <= data.Length; i += 4)
        {
            seed += Crypt[0x400 + (key & 0xFF)];
            var value = BinaryPrimitives.ReadUInt32LittleEndian(data[i..]) ^ (key + seed);
            key = ((~key << 0x15) + 0x1111_1111) | (key >> 0x0B);
            seed = value + seed + (seed << 5) + 3;
            BinaryPrimitives.WriteUInt32LittleEndian(data[i..], value);
        }
    }

    /// <summary>MPQ name hash: case and slash direction do not matter, as in the client.</summary>
    public static uint HashString(string text, uint type)
    {
        uint seed1 = 0x7FED_7FED;
        uint seed2 = 0xEEEE_EEEE;
        foreach (var raw in text)
        {
            var ch = raw == '/' ? '\\' : raw is >= 'a' and <= 'z' ? (char)(raw - 32) : raw;
            var value = (uint)(ch & 0xFF);
            seed1 = Crypt[type * 256 + value] ^ (seed1 + seed2);
            seed2 = value + seed1 + seed2 + (seed2 << 5) + 3;
        }
        return seed1;
    }

    private static uint[] BuildCrypt()
    {
        var table = new uint[0x500];
        uint seed = 0x0010_0001;
        for (var i = 0; i < 0x100; i++)
        {
            for (var j = 0; j < 5; j++)
            {
                seed = (seed * 125 + 3) % 0x2A_AAAB;
                var high = (seed & 0xFFFF) << 16;
                seed = (seed * 125 + 3) % 0x2A_AAAB;
                table[i + j * 0x100] = high | (seed & 0xFFFF);
            }
        }
        return table;
    }

    public void Dispose() => _stream.Dispose();
}
