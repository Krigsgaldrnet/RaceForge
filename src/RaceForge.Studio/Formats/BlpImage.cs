using System.Buffers.Binary;
using System.Text;

namespace RaceForge.Studio.Formats;

public sealed record DecodedTexture(int Width, int Height, byte[] Rgba)
{
    public int PixelCount => Width * Height;
}

public sealed record TextureLoad(bool Ok, string Message, DecodedTexture? Image);

/// <summary>One texture the viewport draws on the parts that name it, with the wrap flags from its M2Texture record.</summary>
public sealed record PartTexture(DecodedTexture Image, bool WrapX, bool WrapY);

/// <summary>
/// Reads BLP2 palettized color, DXT1, and DXT5. Mip 0 is the only level decoded.
/// Field placement is the BLP2 header on https://wowdev.wiki/BLP.
/// DXT block bytes follow the S3TC layout that page points to.
/// Palettized alpha of 1, 4 and 8 bits, DXT3 and plain BGRA are read too. JPEG and mip levels after the first are not decoded.
/// </summary>
public static class BlpImage
{
    public const int HeaderBytes = 0x94;
    public const int PaletteEntries = 256;
    public const int PaletteBytes = PaletteEntries * 4;
    public const int FileHeaderBytes = HeaderBytes + PaletteBytes;
    public const int VersionField = 0x04;
    public const int ColorEncodingField = 0x08;
    public const int AlphaDepthField = 0x09;
    public const int AlphaTypeField = 0x0A;
    public const int HasMipmapsField = 0x0B;
    public const int WidthField = 0x0C;
    public const int HeightField = 0x10;
    public const int MipOffsetField = 0x14;
    public const int MipSizeField = 0x54;
    public const int PaletteField = 0x94;
    public const byte EncodingPalettized = 1;
    public const byte EncodingDxt = 2;
    public const byte AlphaTypeDxt1 = 0;
    public const byte AlphaTypeDxt3 = 1;
    public const byte AlphaTypeDxt5 = 7;
    public const byte EncodingBgra = 3;
    public const int Dxt1BlockBytes = 8;
    public const int Dxt5BlockBytes = 16;
    public const uint SupportedVersion = 1;

    public static TextureLoad Decode(string path)
    {
        byte[] file;
        try
        {
            file = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            return new TextureLoad(false, $"Could not read {path}. {ex.Message}", null);
        }
        var decoded = Decode(file);
        return decoded.Ok
            ? decoded with { Message = $"{Path.GetFileName(path)} {decoded.Message}" }
            : new TextureLoad(false, $"{path}: {decoded.Message}", null);
    }

    public static TextureLoad Decode(byte[] file)
    {
        if (file.Length < FileHeaderBytes)
            return Fail($"The file is {file.Length} bytes. A BLP2 header plus the 256-entry palette is {FileHeaderBytes} bytes.");
        var magic = Encoding.ASCII.GetString(file, 0, 4);
        if (magic != "BLP2")
            return Fail($"The file starts with {magic}. This decoder reads BLP2 only.");
        var version = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(VersionField));
        if (version != SupportedVersion)
            return Fail($"BLP2 version is {version}. The published header says version is 1.");
        var encoding = file[ColorEncodingField];
        var alpha = file[AlphaDepthField];
        var alphaType = file[AlphaTypeField];
        var width = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(WidthField));
        var height = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(HeightField));
        if (width <= 0 || height <= 0)
            return Fail($"The image is {width} by {height}.");
        var pixels = (long)width * height;
        if (pixels > int.MaxValue)
            return Fail($"The image is {width} by {height}, which is too many pixels to store.");
        var offset = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(MipOffsetField));
        var size = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(MipSizeField));
        if (encoding == EncodingPalettized)
            return DecodePalettized(file, width, height, pixels, alpha, offset, size);
        if (encoding == EncodingBgra)
            return DecodeBgra(file, width, height, pixels, offset, size);
        if (encoding == EncodingDxt && alphaType == AlphaTypeDxt3)
            return DecodeDxt3(file, width, height, pixels, offset, size);
        if (encoding == EncodingDxt && alphaType == AlphaTypeDxt5)
            return DecodeDxt5(file, width, height, pixels, alpha, offset, size);
        if (encoding == EncodingDxt)
            return DecodeDxt1(file, width, height, pixels, alpha, alphaType, offset, size);
        return Fail($"Color encoding is {encoding}. This decoder reads palettized (1), DXT1, DXT3 and DXT5 (encoding 2, alpha type 0, 1 or 7), and plain BGRA (3).");
    }

    private static TextureLoad DecodePalettized(byte[] file, int width, int height, long pixels, byte alpha, int offset, int size)
    {
        if (alpha is not (0 or 1 or 4 or 8))
            return Fail($"Alpha bit depth is {alpha}. Palettized images use depth 0, 1, 4 or 8.");
        var alphaBytes = (pixels * alpha + 7) / 8;
        if (offset < FileHeaderBytes || size < pixels + alphaBytes || offset > file.Length - size)
            return Fail($"Mip 0 is {size} bytes at {offset}. A palettized image is one index byte per pixel plus {alpha}-bit alpha, {pixels + alphaBytes} bytes, after the {FileHeaderBytes}-byte header.");

        var rgba = new byte[pixels * 4];
        for (var i = 0; i < pixels; i++)
        {
            var index = file[offset + i];
            var at = PaletteField + index * 4;
            rgba[i * 4] = file[at + 2];
            rgba[i * 4 + 1] = file[at + 1];
            rgba[i * 4 + 2] = file[at];
            rgba[i * 4 + 3] = alpha switch
            {
                1 => (byte)(((file[offset + pixels + i / 8] >> (i % 8)) & 1) * 255),
                4 => (byte)(((file[offset + pixels + i / 2] >> (i % 2 * 4)) & 15) * 17),
                8 => file[offset + pixels + i],
                _ => 255
            };
        }
        return new TextureLoad(true, $"is a palettized BLP, {width} by {height}, {(int)pixels} pixels.", new DecodedTexture(width, height, rgba));
    }

    private static TextureLoad DecodeDxt1(byte[] file, int width, int height, long pixels, byte alpha, byte alphaType, int offset, int size)
    {
        if (alphaType == AlphaTypeDxt5)
            return Fail("Alpha type 7 is DXT5, a 16-byte block. The DXT1 path was not used.");
        if (alphaType != AlphaTypeDxt1)
            return Fail($"Alpha type {alphaType} is not DXT1. DXT1 is alpha type 0 and an 8-byte block.");
        var blocksWide = (width + 3) / 4;
        var blocksHigh = (height + 3) / 4;
        var expected = blocksWide * blocksHigh * Dxt1BlockBytes;
        if (offset < FileHeaderBytes || size < expected || offset > file.Length - size)
            return Fail($"Mip 0 is {size} bytes at {offset}. DXT1 at this size is {blocksWide} by {blocksHigh} blocks, {expected} bytes, after the {FileHeaderBytes}-byte header.");

        var rgba = new byte[pixels * 4];
        var block = 0;
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++)
            {
                var at = offset + block * Dxt1BlockBytes;
                DecodeDxt1Block(file.AsSpan(at, Dxt1BlockBytes), rgba, width, height, bx * 4, by * 4, fourColor: false);
                block++;
            }
        }
        return new TextureLoad(true, $"is a DXT1 BLP, {width} by {height}, {(int)pixels} pixels.", new DecodedTexture(width, height, rgba));
    }

    private static TextureLoad DecodeDxt5(byte[] file, int width, int height, long pixels, byte alpha, int offset, int size)
    {
        if (alpha != 8)
            return Fail($"Alpha bit depth is {alpha}. DXT5 in this decoder is alpha depth 8 and alpha type 7, a 16-byte block.");
        var blocksWide = (width + 3) / 4;
        var blocksHigh = (height + 3) / 4;
        var expected = blocksWide * blocksHigh * Dxt5BlockBytes;
        if (offset < FileHeaderBytes || size < expected || offset > file.Length - size)
            return Fail($"Mip 0 is {size} bytes at {offset}. DXT5 at this size is {blocksWide} by {blocksHigh} blocks, {expected} bytes. Alpha type 7 is DXT5, a 16-byte block.");

        var rgba = new byte[pixels * 4];
        var block = 0;
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++)
            {
                var at = offset + block * Dxt5BlockBytes;
                DecodeDxt5Block(file.AsSpan(at, Dxt5BlockBytes), rgba, width, height, bx * 4, by * 4);
                block++;
            }
        }
        return new TextureLoad(true, $"is a DXT5 BLP, {width} by {height}, {(int)pixels} pixels.", new DecodedTexture(width, height, rgba));
    }

    private static TextureLoad DecodeDxt3(byte[] file, int width, int height, long pixels, int offset, int size)
    {
        var blocksWide = (width + 3) / 4;
        var blocksHigh = (height + 3) / 4;
        var expected = blocksWide * blocksHigh * Dxt5BlockBytes;
        if (offset < FileHeaderBytes || size < expected || offset > file.Length - size)
            return Fail($"Mip 0 is {size} bytes at {offset}. DXT3 at this size is {expected} bytes.");
        var rgba = new byte[pixels * 4];
        var block = 0;
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++)
            {
                var at = offset + block * Dxt5BlockBytes;
                DecodeDxt1Block(file.AsSpan(at + 8, Dxt1BlockBytes), rgba, width, height, bx * 4, by * 4, fourColor: true);
                // Explicit 4-bit alpha, two pixels per byte.
                for (var i = 0; i < 16; i++)
                {
                    var px = bx * 4 + i % 4;
                    var py = by * 4 + i / 4;
                    if (px < width && py < height)
                        rgba[(py * width + px) * 4 + 3] = (byte)(((file[at + i / 2] >> (i % 2 * 4)) & 15) * 17);
                }
                block++;
            }
        }
        return new TextureLoad(true, $"is a DXT3 BLP, {width} by {height}, {(int)pixels} pixels.", new DecodedTexture(width, height, rgba));
    }

    private static TextureLoad DecodeBgra(byte[] file, int width, int height, long pixels, int offset, int size)
    {
        if (offset < FileHeaderBytes || size < pixels * 4 || offset > file.Length - size)
            return Fail($"Mip 0 is {size} bytes at {offset}. Plain BGRA at this size is {pixels * 4} bytes.");
        var rgba = new byte[pixels * 4];
        for (var i = 0; i < pixels; i++)
        {
            rgba[i * 4] = file[offset + i * 4 + 2];
            rgba[i * 4 + 1] = file[offset + i * 4 + 1];
            rgba[i * 4 + 2] = file[offset + i * 4];
            rgba[i * 4 + 3] = file[offset + i * 4 + 3];
        }
        return new TextureLoad(true, $"is a BGRA BLP, {width} by {height}, {(int)pixels} pixels.", new DecodedTexture(width, height, rgba));
    }

    private static void DecodeDxt5Block(ReadOnlySpan<byte> block, byte[] rgba, int width, int height, int originX, int originY)
    {
        Span<byte> alpha = stackalloc byte[8];
        var alpha0 = block[0];
        var alpha1 = block[1];
        alpha[0] = alpha0;
        alpha[1] = alpha1;
        if (alpha0 > alpha1)
        {
            alpha[2] = (byte)((6 * alpha0 + alpha1) / 7);
            alpha[3] = (byte)((5 * alpha0 + 2 * alpha1) / 7);
            alpha[4] = (byte)((4 * alpha0 + 3 * alpha1) / 7);
            alpha[5] = (byte)((3 * alpha0 + 4 * alpha1) / 7);
            alpha[6] = (byte)((2 * alpha0 + 5 * alpha1) / 7);
            alpha[7] = (byte)((alpha0 + 6 * alpha1) / 7);
        }
        else
        {
            alpha[2] = (byte)((4 * alpha0 + alpha1) / 5);
            alpha[3] = (byte)((3 * alpha0 + 2 * alpha1) / 5);
            alpha[4] = (byte)((2 * alpha0 + 3 * alpha1) / 5);
            alpha[5] = (byte)((alpha0 + 4 * alpha1) / 5);
            alpha[6] = 0;
            alpha[7] = 255;
        }
        ulong bits = 0;
        for (var i = 0; i < 6; i++)
            bits |= (ulong)block[2 + i] << (8 * i);
        DecodeDxt1Block(block.Slice(8, 8), rgba, width, height, originX, originY, fourColor: true);
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var px = originX + x;
                var py = originY + y;
                if (px >= width || py >= height)
                    continue;
                var code = (int)((bits >> (3 * (4 * y + x))) & 7);
                rgba[(py * width + px) * 4 + 3] = alpha[code];
            }
        }
    }

    private static void DecodeDxt1Block(ReadOnlySpan<byte> block, byte[] rgba, int width, int height, int originX, int originY, bool fourColor)
    {
        var color0 = block[0] | (block[1] << 8);
        var color1 = block[2] | (block[3] << 8);
        Span<byte> colors = stackalloc byte[16];
        Expand565(color0, colors, 0);
        Expand565(color1, colors, 4);
        if (fourColor || color0 > color1)
        {
            Mix(colors, 0, 4, 2, 1, 8);
            Mix(colors, 0, 4, 1, 2, 12);
        }
        else
        {
            colors[8] = (byte)((colors[0] + colors[4]) / 2);
            colors[9] = (byte)((colors[1] + colors[5]) / 2);
            colors[10] = (byte)((colors[2] + colors[6]) / 2);
            colors[11] = 255;
            colors[12] = 0;
            colors[13] = 0;
            colors[14] = 0;
            colors[15] = 0;
        }
        var bits = (uint)(block[4] | (block[5] << 8) | (block[6] << 16) | (block[7] << 24));
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var px = originX + x;
                var py = originY + y;
                if (px >= width || py >= height)
                    continue;
                var code = (int)((bits >> (2 * (4 * y + x))) & 3);
                var source = code * 4;
                var dest = (py * width + px) * 4;
                rgba[dest] = colors[source];
                rgba[dest + 1] = colors[source + 1];
                rgba[dest + 2] = colors[source + 2];
                rgba[dest + 3] = colors[source + 3];
            }
        }
    }

    private static void Expand565(int packed, Span<byte> colors, int at)
    {
        var red = (packed >> 11) & 31;
        var green = (packed >> 5) & 63;
        var blue = packed & 31;
        colors[at] = (byte)((red * 255 + 15) / 31);
        colors[at + 1] = (byte)((green * 255 + 31) / 63);
        colors[at + 2] = (byte)((blue * 255 + 15) / 31);
        colors[at + 3] = 255;
    }

    private static void Mix(Span<byte> colors, int first, int second, int firstWeight, int secondWeight, int at)
    {
        var divisor = firstWeight + secondWeight;
        for (var channel = 0; channel < 3; channel++)
            colors[at + channel] = (byte)((firstWeight * colors[first + channel] + secondWeight * colors[second + channel]) / divisor);
        colors[at + 3] = 255;
    }

    public static void WritePalettized(string path, int width, int height, byte[] indices, byte[] paletteBgrx)
    {
        if (width <= 0 || height <= 0 || indices.Length != width * height)
            throw new ArgumentException("A palettized image with no alpha needs one index per pixel.");
        if (paletteBgrx.Length != PaletteBytes)
            throw new ArgumentException("The palette is 256 BGRX entries.");
        var file = new byte[FileHeaderBytes + indices.Length];
        "BLP2"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(VersionField), SupportedVersion);
        file[ColorEncodingField] = EncodingPalettized;
        file[AlphaDepthField] = 0;
        file[AlphaTypeField] = 2;
        file[HasMipmapsField] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(WidthField), width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(HeightField), height);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipOffsetField), FileHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipSizeField), indices.Length);
        paletteBgrx.CopyTo(file.AsSpan(PaletteField));
        indices.CopyTo(file.AsSpan(FileHeaderBytes));
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, file);
    }

    public static void WriteChecker(string path)
    {
        var palette = new byte[PaletteBytes];
        WriteBgrx(palette, 0, 0, 0, 255);
        WriteBgrx(palette, 1, 0, 255, 0);
        WriteBgrx(palette, 2, 255, 0, 0);
        WriteBgrx(palette, 3, 0, 255, 255);
        WritePalettized(path, 2, 2, [0, 1, 2, 3], palette);
    }

    public static void WriteDxt1(string path)
    {
        byte[] block =
        [
            0x00, 0xF8,
            0x1F, 0x00,
            0x44, 0x11, 0x44, 0x11
        ];
        var file = new byte[FileHeaderBytes + block.Length];
        "BLP2"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(VersionField), SupportedVersion);
        file[ColorEncodingField] = EncodingDxt;
        file[AlphaDepthField] = 0;
        file[AlphaTypeField] = AlphaTypeDxt1;
        file[HasMipmapsField] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(WidthField), 4);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(HeightField), 4);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipOffsetField), FileHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipSizeField), block.Length);
        block.CopyTo(file.AsSpan(FileHeaderBytes));
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, file);
    }

    public static void WriteDxt5(string path)
    {
        byte[] block =
        [
            255, 0,
            0x08, 0x00, 0x00, 0x00, 0x00, 0x00,
            0x00, 0xF8,
            0x1F, 0x00,
            0x44, 0x11, 0x44, 0x11
        ];
        var file = new byte[FileHeaderBytes + block.Length];
        "BLP2"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(VersionField), SupportedVersion);
        file[ColorEncodingField] = EncodingDxt;
        file[AlphaDepthField] = 8;
        file[AlphaTypeField] = AlphaTypeDxt5;
        file[HasMipmapsField] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(WidthField), 4);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(HeightField), 4);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipOffsetField), FileHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipSizeField), block.Length);
        block.CopyTo(file.AsSpan(FileHeaderBytes));
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, file);
    }

    /// <summary>Full-color BLP2 with 8-bit alpha (encoding 3), which the 3.3.5 client reads. No mip levels.</summary>
    public static void WriteBgra(string path, int width, int height, byte[] rgba)
    {
        if (rgba.Length != width * height * 4)
            throw new ArgumentException("RGBA needs four bytes per pixel.");
        var file = new byte[FileHeaderBytes + rgba.Length];
        "BLP2"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(VersionField), SupportedVersion);
        file[ColorEncodingField] = EncodingBgra;
        file[AlphaDepthField] = 8;
        file[AlphaTypeField] = 8;
        file[HasMipmapsField] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(WidthField), width);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(HeightField), height);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipOffsetField), FileHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(MipSizeField), rgba.Length);
        for (var i = 0; i < width * height; i++)
        {
            file[FileHeaderBytes + i * 4] = rgba[i * 4 + 2];
            file[FileHeaderBytes + i * 4 + 1] = rgba[i * 4 + 1];
            file[FileHeaderBytes + i * 4 + 2] = rgba[i * 4];
            file[FileHeaderBytes + i * 4 + 3] = rgba[i * 4 + 3];
        }
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, file);
    }

    public static void WriteFromRgba(string path, int width, int height, byte[] rgba)
    {
        if (rgba.Length != width * height * 4)
            throw new ArgumentException("RGBA needs four bytes per pixel.");
        var palette = new byte[PaletteBytes];
        for (var index = 0; index < PaletteEntries; index++)
        {
            var red = (byte)((((index >> 5) & 7) * 255 + 3) / 7);
            var green = (byte)((((index >> 2) & 7) * 255 + 3) / 7);
            var blue = (byte)(((index & 3) * 255 + 1) / 3);
            WriteBgrx(palette, index, blue, green, red);
        }
        var indices = new byte[width * height];
        for (var pixel = 0; pixel < indices.Length; pixel++)
        {
            var red = rgba[pixel * 4];
            var green = rgba[pixel * 4 + 1];
            var blue = rgba[pixel * 4 + 2];
            indices[pixel] = (byte)(((red >> 5) << 5) | ((green >> 5) << 2) | (blue >> 6));
        }
        WritePalettized(path, width, height, indices, palette);
    }

    private static void WriteBgrx(byte[] palette, int index, byte blue, byte green, byte red)
    {
        var at = index * 4;
        palette[at] = blue;
        palette[at + 1] = green;
        palette[at + 2] = red;
    }

    private static TextureLoad Fail(string message) => new(false, message, null);
}
