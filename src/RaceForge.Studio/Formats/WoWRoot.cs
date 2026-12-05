using System.Buffers.Binary;

namespace RaceForge.Studio.Formats;

public sealed record WoWRootRead(bool Ok, string Message, Dictionary<uint, List<byte[]>> ContentKeys);

/// <summary>
/// Reads FileDataID to content-key pairs from a decoded WoW root.
/// The block layout matches the TSFM root reader used by wow.export for version 2.
/// A file id can have one key per locale block. The caller keeps a key that exists in the local archives.
/// </summary>
public static class WoWRoot
{
    public const uint NoNameHash = 0x10000000;

    public static WoWRootRead Read(byte[] file, IReadOnlySet<uint> wanted)
    {
        if (file.Length < 24 || System.Text.Encoding.ASCII.GetString(file, 0, 4) != "TSFM")
            return new WoWRootRead(false, "The root does not start with TSFM. No file ids were read.", []);
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        var version = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(8));
        if (headerSize != 24 || version != 2)
            return new WoWRootRead(false, $"Root header size {headerSize}, version {version}. This reader handles TSFM version 2 with a 24-byte header.", []);
        var total = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(12));
        var named = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(16));
        return ReadVersion2(file, 24, total != named, wanted);
    }

    public static List<byte[]>? ContentKeysFor(byte[] file, uint fileDataId)
    {
        var read = Read(file, new HashSet<uint> { fileDataId });
        return read.ContentKeys.TryGetValue(fileDataId, out var keys) && keys.Count > 0 ? keys : null;
    }

    private static WoWRootRead ReadVersion2(byte[] file, int offset, bool allowNameless, IReadOnlySet<uint> wanted)
    {
        var found = new Dictionary<uint, List<byte[]>>();
        var blocks = 0;
        while (offset < file.Length)
        {
            if (offset + 17 > file.Length)
            {
                return new WoWRootRead(false, $"Root block {blocks} at {offset} is shorter than the version 2 header.", found);
            }
            var count = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset));
            var flags1 = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset + 8));
            var flags2 = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset + 12));
            var flags3 = file[offset + 16];
            var contentFlags = flags1 | flags2 | ((uint)flags3 << 17);
            offset += 17;
            if (count < 0 || count > 2_000_000)
            {
                return new WoWRootRead(false, $"Root block {blocks} has count {count}.", found);
            }
            var bytes = (long)count * 20;
            if ((contentFlags & NoNameHash) == 0 || !allowNameless)
                bytes += (long)count * 8;
            if (bytes > file.Length - offset)
            {
                return new WoWRootRead(false, $"Root block {blocks} needs {bytes} bytes and {file.Length - offset} remain.", found);
            }
            var id = 0;
            var idStart = offset;
            var keyStart = offset + count * 4;
            for (var i = 0; i < count; i++)
            {
                id += BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(idStart + i * 4));
                if (id >= 0 && wanted.Contains((uint)id))
                {
                    found.TryGetValue((uint)id, out var existing);
                    if (existing is null || existing.Count < 8)
                    {
                        var key = new byte[16];
                        Buffer.BlockCopy(file, keyStart + i * 16, key, 0, 16);
                        if (existing is null)
                        {
                            existing = [];
                            found[(uint)id] = existing;
                        }
                        existing.Add(key);
                    }
                }
                id++;
            }
            offset += (int)bytes;
            blocks++;
        }
        return new WoWRootRead(true, $"{found.Count} matching file ids in {blocks} blocks.", found);
    }
}
