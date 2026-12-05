using System.Buffers.Binary;
using System.Numerics;

namespace RaceForge.Studio.Formats;

/// <summary>Salsa20/20 (https://cr.yp.to/snuffle/spec.pdf) as BLTE 'E' chunks use it: a 16-byte TACT key and an 8-byte nonce.</summary>
public static class Salsa20
{
    public static byte[] Xor(byte[] key, byte[] nonce, ReadOnlySpan<byte> data)
    {
        if (key.Length != 16 || nonce.Length != 8)
            throw new ArgumentException("Salsa20 here takes a 16-byte key and an 8-byte nonce.");
        Span<uint> input = stackalloc uint[16];
        input[0] = 0x61707865; input[5] = 0x3120646e; input[10] = 0x79622d36; input[15] = 0x6b206574; // "expand 16-byte k"
        for (var i = 0; i < 4; i++)
        {
            input[1 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4));
            input[11 + i] = input[1 + i];
        }
        input[6] = BinaryPrimitives.ReadUInt32LittleEndian(nonce);
        input[7] = BinaryPrimitives.ReadUInt32LittleEndian(nonce.AsSpan(4));
        var output = new byte[data.Length];
        Span<uint> x = stackalloc uint[16];
        Span<byte> block = stackalloc byte[64];
        ulong counter = 0;
        for (var at = 0; at < data.Length; at += 64, counter++)
        {
            input[8] = (uint)counter;
            input[9] = (uint)(counter >> 32);
            input.CopyTo(x);
            for (var round = 0; round < 10; round++)
            {
                Quarter(x, 0, 4, 8, 12); Quarter(x, 5, 9, 13, 1); Quarter(x, 10, 14, 2, 6); Quarter(x, 15, 3, 7, 11);
                Quarter(x, 0, 1, 2, 3); Quarter(x, 5, 6, 7, 4); Quarter(x, 10, 11, 8, 9); Quarter(x, 15, 12, 13, 14);
            }
            for (var i = 0; i < 16; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(block[(i * 4)..], x[i] + input[i]);
            for (var i = 0; i < 64 && at + i < data.Length; i++)
                output[at + i] = (byte)(data[at + i] ^ block[i]);
        }
        return output;
    }

    private static void Quarter(Span<uint> x, int a, int b, int c, int d)
    {
        x[b] ^= BitOperations.RotateLeft(x[a] + x[d], 7);
        x[c] ^= BitOperations.RotateLeft(x[b] + x[a], 9);
        x[d] ^= BitOperations.RotateLeft(x[c] + x[b], 13);
        x[a] ^= BitOperations.RotateLeft(x[d] + x[c], 18);
    }
}
