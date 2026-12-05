using System.Buffers.Binary;
using System.Text;

namespace RaceForge.Studio.Formats;

public sealed record WavInfo(int SampleRate, int Channels);

public sealed record WavRead(bool Ok, string Message, WavInfo? Info);

/// <summary>
/// Reads the PCM fmt chunk from a RIFF WAVE file.
/// The field order is the one published for WAVE PCM: format tag, channel count, then sample rate.
/// </summary>
public static class WavFile
{
    public static WavRead Read(string path)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return new WavRead(false, $"Could not read {path}. {ex.Message}", null);
        }
        return Read(file);
    }

    public static WavRead Read(byte[] file)
    {
        if (file.Length < 12 || Encoding.ASCII.GetString(file, 0, 4) != "RIFF" || Encoding.ASCII.GetString(file, 8, 4) != "WAVE")
            return new WavRead(false, "The file is not a RIFF WAVE.", null);

        var offset = 12;
        while (offset + 8 <= file.Length)
        {
            var id = Encoding.ASCII.GetString(file, offset, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset + 4));
            if (size < 0 || offset + 8L + size > file.Length)
                return new WavRead(false, "A WAVE chunk extends past the end of the file.", null);
            if (id == "fmt ")
            {
                if (size < 16)
                    return new WavRead(false, "The fmt chunk is shorter than the 16-byte PCM format.", null);
                var format = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset + 8));
                if (format != 1)
                    return new WavRead(false, $"The fmt format tag is {format}. This reader reads PCM (1) only.", null);
                var channels = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(offset + 10));
                var rate = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(offset + 12));
                if (channels == 0 || rate <= 0)
                    return new WavRead(false, $"The fmt chunk says {channels} channels at {rate} Hz.", null);
                return new WavRead(true, $"{rate} Hz, {channels} channel(s).", new WavInfo(rate, channels));
            }
            offset += 8 + size + (size & 1);
        }
        return new WavRead(false, "The WAVE file has no fmt chunk.", null);
    }

    public static void WritePcm(string path, int sampleRate, int channels)
    {
        if (sampleRate <= 0 || channels <= 0)
            throw new ArgumentException("Sample rate and channel count must be positive.");
        const int samples = 4;
        var dataBytes = samples * channels;
        var chunkSize = 4 + 24 + 8 + dataBytes;
        var file = new byte[8 + chunkSize];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(file, 0);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), chunkSize);
        Encoding.ASCII.GetBytes("WAVE").CopyTo(file, 8);
        Encoding.ASCII.GetBytes("fmt ").CopyTo(file, 12);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(22), (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(28), sampleRate * channels);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(32), (ushort)channels);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(34), 8);
        Encoding.ASCII.GetBytes("data").CopyTo(file, 36);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(40), dataBytes);
        for (var i = 0; i < dataBytes; i++)
            file[44 + i] = 128;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, file);
    }
}
