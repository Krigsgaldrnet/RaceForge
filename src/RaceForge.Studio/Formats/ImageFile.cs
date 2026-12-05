using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace RaceForge.Studio.Formats;

public sealed record ImageLoad(bool Ok, string Message, int Width, int Height, byte[]? Rgba);

/// <summary>
/// Reads an uncompressed BMP or a non-interlaced 8-bit PNG into RGBA.
/// A BLP is not decoded here.
/// </summary>
public static class ImageFile
{
    public static ImageLoad Read(string path)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return new ImageLoad(false, $"Could not read {path}. {ex.Message}", 0, 0, null);
        }
        var extension = Path.GetExtension(path);
        if (extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
            return ReadBmp(file);
        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
            return ReadPng(file);
        return new ImageLoad(false, $"{path} is not a .bmp or .png.", 0, 0, null);
    }

    private static ImageLoad ReadBmp(byte[] file)
    {
        if (file.Length < 54 || file[0] != (byte)'B' || file[1] != (byte)'M')
            return new ImageLoad(false, "The file is not a BMP.", 0, 0, null);
        var pixelOffset = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(10));
        var width = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(18));
        var height = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(22));
        var planes = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(26));
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(28));
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(30));
        if (planes != 1 || compression != 0 || (bits != 24 && bits != 32) || width <= 0 || height == 0)
            return new ImageLoad(false, $"This BMP is {width} by {height}, {bits} bits, compression {compression}. Only uncompressed 24-bit and 32-bit BMP files are converted.", 0, 0, null);
        var topDown = height < 0;
        if (topDown)
            height = -height;
        if ((long)width * height > 4096L * 4096L)
            return new ImageLoad(false, $"The image is {width} by {height}, which is too many pixels to convert.", 0, 0, null);
        var stride = ((width * bits + 31) / 32) * 4;
        if (pixelOffset < 54 || (long)pixelOffset + (long)stride * height > file.Length)
            return new ImageLoad(false, "The BMP pixel array does not fit in the file.", 0, 0, null);
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var sourceRow = topDown ? y : height - 1 - y;
            var row = pixelOffset + sourceRow * stride;
            for (var x = 0; x < width; x++)
            {
                var at = row + x * (bits / 8);
                var dest = (y * width + x) * 4;
                rgba[dest] = file[at + 2];
                rgba[dest + 1] = file[at + 1];
                rgba[dest + 2] = file[at];
                rgba[dest + 3] = bits == 32 ? file[at + 3] : (byte)255;
            }
        }
        return new ImageLoad(true, $"Read a {width} by {height} BMP.", width, height, rgba);
    }

    private static ImageLoad ReadPng(byte[] file)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (file.Length < 8 || !file.AsSpan(0, 8).SequenceEqual(signature))
            return new ImageLoad(false, "The file is not a PNG.", 0, 0, null);
        var cursor = 8;
        var width = 0;
        var height = 0;
        var colorType = -1;
        using var data = new MemoryStream();
        while (cursor + 8 <= file.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(cursor));
            var type = Encoding.ASCII.GetString(file, cursor + 4, 4);
            if (length < 0 || cursor + 12L + length > file.Length)
                return new ImageLoad(false, "A PNG chunk does not fit in the file.", 0, 0, null);
            var chunk = file.AsSpan(cursor + 8, length);
            if (type == "IHDR")
            {
                if (length < 13)
                    return new ImageLoad(false, "The PNG header is short.", 0, 0, null);
                width = BinaryPrimitives.ReadInt32BigEndian(chunk);
                height = BinaryPrimitives.ReadInt32BigEndian(chunk[4..]);
                var depth = chunk[8];
                colorType = chunk[9];
                if (depth != 8 || (colorType != 2 && colorType != 6) || chunk[10] != 0 || chunk[11] != 0 || chunk[12] != 0)
                    return new ImageLoad(false, $"This PNG is depth {depth}, color type {colorType}. Only non-interlaced 8-bit RGB or RGBA is converted.", 0, 0, null);
                if (width <= 0 || height <= 0 || (long)width * height > 4096L * 4096L)
                    return new ImageLoad(false, $"The image is {width} by {height}, which is too many pixels to convert.", 0, 0, null);
            }
            else if (type == "IDAT")
                data.Write(chunk);
            else if (type == "IEND")
                break;
            cursor += 12 + length;
        }
        if (width == 0 || colorType < 0 || data.Length < 2)
            return new ImageLoad(false, "The PNG has no image data.", 0, 0, null);
        var channels = colorType == 6 ? 4 : 3;
        var raw = Inflate(data.ToArray());
        var expected = (long)height * (1 + (long)width * channels);
        if (raw is null || raw.Length < expected)
            return new ImageLoad(false, "The PNG image data could not be inflated.", 0, 0, null);
        var rgba = new byte[width * height * 4];
        var previous = new byte[width * channels];
        var current = new byte[width * channels];
        var source = 0;
        for (var y = 0; y < height; y++)
        {
            var filter = raw[source++];
            if (filter > 4)
                return new ImageLoad(false, $"PNG filter {filter} is not one of the five standard filters.", 0, 0, null);
            for (var i = 0; i < current.Length; i++)
            {
                var left = i >= channels ? current[i - channels] : 0;
                var up = previous[i];
                var value = raw[source++];
                current[i] = (byte)(value + filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, i >= channels ? previous[i - channels] : 0),
                    _ => 0
                });
            }
            for (var x = 0; x < width; x++)
            {
                var dest = (y * width + x) * 4;
                var at = x * channels;
                rgba[dest] = current[at];
                rgba[dest + 1] = current[at + 1];
                rgba[dest + 2] = current[at + 2];
                rgba[dest + 3] = channels == 4 ? current[at + 3] : (byte)255;
            }
            (previous, current) = (current, previous);
        }
        return new ImageLoad(true, $"Read a {width} by {height} PNG.", width, height, rgba);
    }

    private static byte[]? Inflate(byte[] zlib)
    {
        if (zlib.Length < 6)
            return null;
        try
        {
            using var input = new MemoryStream(zlib, 2, zlib.Length - 6);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            deflate.CopyTo(output);
            return output.ToArray();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int Paeth(int left, int up, int upLeft)
    {
        var estimate = left + up - upLeft;
        var leftDistance = Math.Abs(estimate - left);
        var upDistance = Math.Abs(estimate - up);
        var diagonal = Math.Abs(estimate - upLeft);
        if (leftDistance <= upDistance && leftDistance <= diagonal)
            return left;
        return upDistance <= diagonal ? up : upLeft;
    }
}
