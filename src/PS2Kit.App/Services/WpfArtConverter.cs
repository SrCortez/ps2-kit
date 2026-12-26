using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS2Kit.Core.Art;

namespace PS2Kit.App.Services;

/// <summary>Converts art with the imaging classes of Windows (WPF): no library of our own. Works on any thread.</summary>
public sealed class WpfArtConverter : IArtConverter
{
    /// <summary>Up to this difference of proportion the edges are cut; above it the picture is kept whole, with bars.</summary>
    private const double MaxCropDifference = 0.12;
    private const long MaxFileBytes = 64L * 1024 * 1024;
    private const long MaxPixels = 100_000_000;

    public ArtConversion Convert(string sourcePath, ArtType type, string targetPath)
    {
        if (new FileInfo(sourcePath).Length > MaxFileBytes) throw new ArtConvertException(Strings.Art_LocalTooBig);
        var file = new MemoryStream(File.ReadAllBytes(sourcePath)); // from here on, a failure is about the content, not the disk
        var header = ImageHeader.TryRead(file) ?? throw new ArtConvertException(Strings.Art_LocalNotImage);
        if ((long)header.Width * header.Height > MaxPixels) throw new ArtConvertException(Strings.Art_LocalTooBig);

        var png = new MemoryStream();
        ArtFit fit;
        try
        {
            file.Position = 0;
            var encoder = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off };
            encoder.Frames.Add(BitmapFrame.Create(Draw(file, type, out fit)));
            encoder.Save(png);
        }
        catch (OutOfMemoryException) { throw new ArtConvertException(Strings.Art_LocalTooBig); }
        // The codecs of Windows report a bad picture with many types of exception, and here nothing else can fail.
        catch (Exception) { throw new ArtConvertException(Strings.Art_LocalDamaged); }
        File.WriteAllBytes(targetPath, png.ToArray());
        var (width, height) = ArtStandard.SizeOf(type);
        return new ArtConversion(width, height, fit);
    }

    private static BitmapSource Draw(Stream file, ArtType type, out ArtFit fit)
    {
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        // Colours multiplied by the transparency while the size changes: otherwise soft edges get a dark outline.
        BitmapSource image = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        if (AngleOf(frame) is var angle and not 0) image = new TransformedBitmap(image, new RotateTransform(angle));

        var (width, height) = ArtStandard.SizeOf(type);
        double ratio = (double)image.PixelWidth / image.PixelHeight / ((double)width / height);
        int drawnWidth = width, drawnHeight = height;
        fit = ArtFit.Resized;
        if (Math.Abs(ratio - 1) <= MaxCropDifference)
        {
            int w = Math.Clamp((int)Math.Round(image.PixelWidth / Math.Max(ratio, 1)), 1, image.PixelWidth);
            int h = Math.Clamp((int)Math.Round(image.PixelHeight * Math.Min(ratio, 1)), 1, image.PixelHeight);
            if (w < image.PixelWidth || h < image.PixelHeight) fit = ArtFit.Cropped;
            image = new CroppedBitmap(image, new Int32Rect((image.PixelWidth - w) / 2, (image.PixelHeight - h) / 2, w, h));
        }
        else
        {
            fit = ArtFit.Padded;
            if (ratio > 1) drawnHeight = Math.Max(1, (int)Math.Round(height / ratio));
            else drawnWidth = Math.Max(1, (int)Math.Round(width * ratio));
        }

        image = new TransformedBitmap(image, new ScaleTransform((double)drawnWidth / image.PixelWidth, (double)drawnHeight / image.PixelHeight));
        int gotWidth = image.PixelWidth, gotHeight = image.PixelHeight;
        var from = new uint[gotWidth * gotHeight];
        image.CopyPixels(from, gotWidth * 4, 0);

        var canvas = new uint[width * height];
        // A cover that goes in whole (a lying-down Super Nintendo box in the standing frame of OPL) gets clear bars, so the
        // theme shows behind it; backgrounds and screenshots keep black ones, because they must cover everything.
        bool clearBars = type is ArtType.ICO or ArtType.LGO || (fit == ArtFit.Padded && type is ArtType.COV or ArtType.COV2);
        if (!clearBars) Array.Fill(canvas, 0xFF000000);
        int left = (width - drawnWidth) / 2, top = (height - drawnHeight) / 2;
        for (int y = 0; y < drawnHeight; y++)
            for (int x = 0; x < drawnWidth; x++)
                // Windows may round the new size one point short: the last line or column is repeated.
                canvas[(top + y) * width + left + x] = from[Math.Min(y, gotHeight - 1) * gotWidth + Math.Min(x, gotWidth - 1)];

        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, canvas, width * 4);
        return new FormatConvertedBitmap(result, canvas.All(p => p >> 24 == 255) ? PixelFormats.Bgr24 : PixelFormats.Bgra32, null, 0);
    }

    /// <summary>Phones save the photo as the sensor saw it and note how to turn it (EXIF orientation).</summary>
    private static double AngleOf(BitmapFrame frame)
    {
        try
        {
            return (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") switch
            {
                (ushort)3 => 180,
                (ushort)6 => 90,
                (ushort)8 => 270,
                _ => 0,
            };
        }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException or IOException) { return 0; } // no such note
    }
}
