using System.Buffers.Binary;
using System.IO.Compression;

namespace RaceForge.Studio.Formats;

/// <summary>Decodes a BLTE blob (https://wowdev.wiki/BLTE) and leaves encrypted ('E') chunks as zeros of their decoded size.</summary>
public static class BlteChunks
{
    public static byte[] Decode(byte[] blob)
    {
        if (blob.Length < 8 || blob[0] != 'B' || blob[1] != 'L' || blob[2] != 'T' || blob[3] != 'E')
            throw new InvalidDataException("Not a BLTE blob.");
        var headerSize = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(4));
        if (headerSize == 0)
            return Chunk(blob.AsSpan(8), -1);
        var count = (blob[9] << 16) | (blob[10] << 8) | blob[11];
        var output = new MemoryStream();
        var offset = headerSize;
        for (var i = 0; i < count; i++)
        {
            var entry = 12 + i * 24;
            var compressed = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(entry));
            var decoded = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(entry + 4));
            output.Write(Chunk(blob.AsSpan(offset, compressed), decoded));
            offset += compressed;
        }
        return output.ToArray();
    }

    private static byte[] Chunk(ReadOnlySpan<byte> chunk, int decoded)
    {
        switch ((char)chunk[0])
        {
            case 'N':
                return chunk[1..].ToArray();
            case 'Z':
                using (var z = new ZLibStream(new MemoryStream(chunk[1..].ToArray()), CompressionMode.Decompress))
                {
                    var output = new MemoryStream();
                    z.CopyTo(output);
                    return output.ToArray();
                }
            case 'E' when decoded >= 0:
                return new byte[decoded];
            default:
                throw new InvalidDataException($"BLTE chunk mode '{(char)chunk[0]}' is not read here.");
        }
    }
}
