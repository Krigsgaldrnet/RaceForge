using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using RaceForge.Studio.Formats;

namespace RaceForge.Studio.ViewModels;

/// <summary>
/// Paint tab: an image (a tattoo, a war paint mark, a rune, a scar) stamped onto the skin like a sticker. It lands on
/// the selected paint layer, so Undo, layers, Show paint and export treat it like brush paint. Transparent parts of
/// the image leave the skin as it is.
/// </summary>
public sealed partial class ViewportViewModel
{
    private DecodedTexture? _stampImage;
    private string _stampName = "";
    private double _stampSize = 12;
    private double _stampTurn;

    public bool ToolStampImage { get => _tool == ViewTool.StampImage; set => SetTool(ViewTool.StampImage, value && _stampImage is not null); }

    public bool HasStampImage => _stampImage is not null;

    public string StampImageName => _stampImage is null ? "No image chosen yet." : $"{_stampName} ({_stampImage.Width} x {_stampImage.Height})";

    /// <summary>How wide the image is on the model, as a share of the model's size.</summary>
    public double StampSize { get => _stampSize; set { if (SetProperty(ref _stampSize, Math.Clamp(value, 1, 80))) OnPropertyChanged(nameof(StampSizeLabel)); } }

    public double StampTurn { get => _stampTurn; set { if (SetProperty(ref _stampTurn, Math.Clamp(value, -180, 180))) OnPropertyChanged(nameof(StampTurnLabel)); } }

    public string StampSizeLabel => $"{_stampSize:0}%";
    public string StampTurnLabel => $"{_stampTurn:0}°";

    /// <summary>Reads a .png, .bmp, .blp, .jpg or .webp to stamp; transparency is kept.</summary>
    public void LoadStampImage(string path)
    {
        var image = ReadAnyImage(path, out var error);
        if (image is null)
        {
            PaintStatus = error;
            return;
        }
        _stampImage = image;
        _stampName = Path.GetFileName(path);
        OnPropertyChanged(nameof(HasStampImage));
        OnPropertyChanged(nameof(StampImageName));
        ToolStampImage = true;
        PaintStatus = $"{_stampName} is ready. Click the model where it goes; Size and Rotate set how it lands. Transparent parts leave the skin as it is.";
    }

    private static DecodedTexture? ReadAnyImage(string path, out string error)
    {
        error = "";
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".blp")
        {
            var blp = BlpImage.Decode(path);
            error = blp.Image is null ? $"{Path.GetFileName(path)} could not be read as a BLP." : "";
            return blp.Image;
        }
        if (extension is ".png" or ".bmp")
        {
            var read = ImageFile.Read(path);
            if (read.Ok && read.Rgba is not null)
                return new DecodedTexture(read.Width, read.Height, read.Rgba);
        }
        // Everything else (and PNGs the small reader does not handle, such as interlaced ones) goes through the UI's decoder.
        try
        {
            using var bitmap = new Bitmap(path);
            var size = bitmap.PixelSize;
            using var target = new WriteableBitmap(size, new Avalonia.Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            using (var frame = target.Lock())
            {
                bitmap.CopyPixels(frame, AlphaFormat.Unpremul);
                var rgba = new byte[size.Width * size.Height * 4];
                for (var y = 0; y < size.Height; y++)
                    Marshal.Copy(frame.Address + y * frame.RowBytes, rgba, y * size.Width * 4, size.Width * 4);
                return new DecodedTexture(size.Width, size.Height, rgba);
            }
        }
        catch (Exception ex)
        {
            error = $"{Path.GetFileName(path)} could not be read as an image. {ex.Message}";
            return null;
        }
    }

    private void StampImageAt(Vector3 point, Vector3 normal)
    {
        if (_stampImage is null || Geometry() is not { } geometry)
            return;
        if (_selectedPaintLayer is null)
            AddPaintLayer("Skin variation", "", "");
        var layer = _selectedPaintLayer!;
        if (!layer.Visible)
        {
            layer.Visible = true;
            _paint.CompositeAll();
            RefreshLayerList();
        }
        var size = _modelSize * (float)_stampSize / 100f;
        var brush = Brush(false);
        _paint.BeginStroke(layer);
        _paint.StampAt(geometry, point, Vector3.Normalize(normal), 0, brush, ImageDecal.Facing(_stampImage, normal, size, (float)_stampTurn));
        if (_mirrorPaint)
            _paint.StampAt(geometry, Mirror(point), Vector3.Normalize(Mirror(normal)), 0, brush, ImageDecal.Facing(_stampImage, Mirror(normal), size, -(float)_stampTurn));
        EndPaintStroke();
        PaintChanged?.Invoke();
    }
}
