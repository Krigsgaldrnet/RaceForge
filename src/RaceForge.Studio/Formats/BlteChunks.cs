using System.Buffers.Binary;
using System.IO.Compression;

namespace RaceForge.Studio.Formats;

/// <summary>
/// Decodes a BLTE blob (https://wowdev.wiki/BLTE). An encrypted ('E') chunk is decrypted when <c>keys</c> knows its
/// TACT key, and otherwise left as zeros of its decoded size.
/// </summary>
public static class BlteChunks
{
    public static byte[] Decode(byte[] blob, Func<ulong, byte[]?>? keys = null)
    {
        if (blob.Length < 8 || blob[0] != 'B' || blob[1] != 'L' || blob[2] != 'T' || blob[3] != 'E')
            throw new InvalidDataException("Not a BLTE blob.");
        var headerSize = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(4));
        if (headerSize == 0)
            return Chunk(blob.AsSpan(8), -1, 0, keys);
        var count = (blob[9] << 16) | (blob[10] << 8) | blob[11];
        var output = new MemoryStream();
        var offset = headerSize;
        for (var i = 0; i < count; i++)
        {
            var entry = 12 + i * 24;
            var compressed = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(entry));
            var decoded = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(entry + 4));
            output.Write(Chunk(blob.AsSpan(offset, compressed), decoded, i, keys));
            offset += compressed;
        }
        return output.ToArray();
    }

    private static byte[] Chunk(ReadOnlySpan<byte> chunk, int decoded, int index, Func<ulong, byte[]?>? keys)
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
            case 'E' when decoded >= 0 || keys is not null:
                return Decrypt(chunk[1..], index, keys) is { } plain ? Chunk(plain, decoded, index, null) : new byte[Math.Max(0, decoded)];
            default:
                throw new InvalidDataException($"BLTE chunk mode '{(char)chunk[0]}' is not read here.");
        }
    }

    /// <summary>
    /// key name size (8), key name (little-endian, as the TACT key lists print it), IV size (4), IV, type 'S', data.
    /// The IV's first four bytes are XORed with the chunk index, as wow.export and CascLib do.
    /// </summary>
    private static byte[]? Decrypt(ReadOnlySpan<byte> body, int index, Func<ulong, byte[]?>? keys)
    {
        if (keys is null || body.Length < 15 || body[0] != 8)
            return null;
        var name = BinaryPrimitives.ReadUInt64LittleEndian(body[1..]);
        var ivSize = body[9];
        if (ivSize is not (4 or 8) || body.Length < 11 + ivSize || body[10 + ivSize] != 'S' || keys(name) is not { Length: 16 } key)
            return null;
        var nonce = new byte[8];
        body.Slice(10, ivSize).CopyTo(nonce);
        for (var i = 0; i < 4; i++)
            nonce[i] ^= (byte)(index >> (i * 8));
        return Salsa20.Xor(key, nonce, body[(11 + ivSize)..]);
    }
}
