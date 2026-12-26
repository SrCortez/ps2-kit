using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;

namespace PS2Kit.App.Services;

/// <summary>
/// Draws the cover OPL shows beside an app: the app's own logo on a dark card, or, for an app without one, a coloured card
/// with its first letters and its name. Drawn with the classes of Windows (WPF), on a thread of its own, so any thread may call it.
/// </summary>
public sealed class WpfAppCoverMaker : IAppCoverMaker
{
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public void Make(AppCoverRequest request, string targetPath)
    {
        byte[]? png = null;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { png = Draw(request); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (png is null) throw new IOException(failure?.Message ?? "", failure);
        File.WriteAllBytes(targetPath, png);
    }

    private static byte[] Draw(AppCoverRequest request)
    {
        var (width, height) = ArtStandard.SizeOf(ArtType.COV);
        var logo = TryLoadLogo(request);
        var title = request.Title.Trim();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var top = logo is null ? ColourOf(title) : Color.FromRgb(8, 14, 34);
            var bottom = logo is null ? Darker(top) : Color.FromRgb(18, 36, 84);
            dc.DrawRectangle(new LinearGradientBrush(top, bottom, 90), null, new Rect(0, 0, width, height));
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1),
                new Rect(5.5, 5.5, width - 11, height - 11), 8, 8);

            if (logo is not null)
            {
                double w = width - 16, h = w * logo.PixelHeight / logo.PixelWidth;
                if (h > height - 40) { h = height - 40; w = h * logo.PixelWidth / logo.PixelHeight; }
                dc.DrawImage(logo, new Rect((width - w) / 2, (height - h) / 2, w, h));
            }
            else
            {
                double cx = width / 2.0, cy = 72, r = 46;
                dc.DrawEllipse(Brushes.White, null, new Point(cx, cy), r, r);
                var letters = Text(Letters(title), 40, new SolidColorBrush(Darker(top, 0.75)), 2 * r - 12, 1);
                dc.DrawText(letters, new Point(cx - letters.WidthIncludingTrailingWhitespace / 2, cy - letters.Height / 2));
                var name = Text(title, 16, Brushes.White, width - 20, 3);
                name.TextAlignment = TextAlignment.Center;
                dc.DrawText(name, new Point(10, 128));
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off };
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static FormattedText Text(string text, double size, Brush brush, double maxWidth, int maxLines) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Bold, size, brush, 1.0)
        {
            MaxTextWidth = maxWidth,
            MaxLineCount = maxLines,
            Trimming = TextTrimming.CharacterEllipsis,
        };

    /// <summary>The first letter of the first two words, or the first two letters of a single word, as they are written.</summary>
    internal static string Letters(string title)
    {
        var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Any(char.IsLetterOrDigit)).ToArray();
        if (words.Length == 0) return "?";
        static string First(string word, int count) => new(word.Where(char.IsLetterOrDigit).Take(count).ToArray());
        return words.Length == 1 ? First(words[0], 2) : (First(words[0], 1) + First(words[1], 1)).ToUpperInvariant();
    }

    /// <summary>One of a few colours, always the same for the same name (so an update does not change the cover).</summary>
    private static Color ColourOf(string title)
    {
        Color[] colours =
        [
            Color.FromRgb(24, 92, 200), Color.FromRgb(20, 140, 110), Color.FromRgb(16, 120, 140),
            Color.FromRgb(170, 60, 150), Color.FromRgb(190, 50, 50), Color.FromRgb(200, 120, 20),
        ];
        uint hash = 2166136261;
        foreach (var c in title.ToUpperInvariant()) hash = (hash ^ c) * 16777619;
        return colours[hash % (uint)colours.Length];
    }

    private static Color Darker(Color c, double keep = 0.3) => Color.FromRgb((byte)(c.R * keep), (byte)(c.G * keep), (byte)(c.B * keep));

    /// <summary>The app's own picture, ready to draw; null when there is none or it cannot be read (then the cover has only the name).</summary>
    private static BitmapSource? TryLoadLogo(AppCoverRequest request)
    {
        if (request.LogoPath is not { } path) return null;
        try
        {
            var file = new MemoryStream(File.ReadAllBytes(path));
            BitmapSource image = BitmapDecoder.Create(file, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if (request.Crop is { Count: 4 } crop)
            {
                var area = new Int32Rect(crop[0], crop[1], crop[2], crop[3]);
                if (area.X < 0 || area.Y < 0 || area.Width < 1 || area.Height < 1
                    || area.X + area.Width > image.PixelWidth || area.Y + area.Height > image.PixelHeight) return null;
                image = new CroppedBitmap(image, area);
            }
            image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            int w = image.PixelWidth, h = image.PixelHeight;
            var px = new uint[w * h];
            image.CopyPixels(px, w * 4, 0);

            if (px.All(p => p >> 24 == 255))
            {
                // A picture with no transparency (letters on its own dark background): the brighter a point, the more it shows,
                // so the dark background of the picture gives way to the card.
                for (int i = 0; i < px.Length; i++)
                {
                    uint p = px[i], brightest = Math.Max(p & 0xFF, Math.Max((p >> 8) & 0xFF, (p >> 16) & 0xFF));
                    px[i] = (brightest << 24) | (p & 0x00FFFFFF);
                }
            }
            else
            {
                // Only the part that has something in it: a logo often comes with empty margins.
                int left = w, top = h, right = -1, bottom = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (px[y * w + x] >> 24 > 8)
                        {
                            left = Math.Min(left, x); right = Math.Max(right, x);
                            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                        }
                if (right < left) return null;
                var whole = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
                var trimmed = new CroppedBitmap(whole, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
                trimmed.Freeze();
                return trimmed;
            }
            var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            result.Freeze();
            return result;
        }
        // The codecs of Windows report a bad picture with many types of exception; a cover without the logo is better than none.
        catch (Exception) { return null; }
    }
}
