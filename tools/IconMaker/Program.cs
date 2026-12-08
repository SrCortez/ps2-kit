using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Gera o ps2kit.ico (PNG dentro do ICO) e, se pedido, um PNG de 256 px, a partir do IconDrawing.xaml
// que fica na mesma pasta do .ico.
// Uso: IconMaker <caminho do .ico> [--png <caminho do .png>]

internal static class Program
{
    private static readonly int[] Sizes = [16, 24, 32, 48, 64, 128, 256];

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 1 || args[0].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Uso: IconMaker <caminho do .ico> [--png <caminho do .png>]");
            return 1;
        }

        string icoPath = Path.GetFullPath(args[0]);
        string? pngPath = null;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--png" && i + 1 < args.Length)
                pngPath = Path.GetFullPath(args[++i]);
            else
            {
                Console.Error.WriteLine("Argumento desconhecido: " + args[i]);
                return 1;
            }
        }

        string xamlPath = Path.Combine(Path.GetDirectoryName(icoPath)!, "IconDrawing.xaml");
        if (!File.Exists(xamlPath))
        {
            Console.Error.WriteLine("Não achei o desenho em " + xamlPath + ". Ponha o .ico na mesma pasta do IconDrawing.xaml.");
            return 1;
        }

        var images = new List<(int Size, byte[] Png)>();
        foreach (int size in Sizes)
        {
            // Carrega o desenho de novo a cada tamanho: a versão pequena perde detalhes e não pode afetar as outras.
            var image = LoadDrawing(xamlPath);
            if (size <= 24)
                Simplify((DrawingGroup)image.Drawing);
            images.Add((size, Render(image, size)));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(icoPath)!);
        File.WriteAllBytes(icoPath, BuildIco(images));
        Console.WriteLine("Ícone gravado em " + icoPath);

        if (pngPath != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
            File.WriteAllBytes(pngPath, images.First(i => i.Size == 256).Png);
            Console.WriteLine("PNG gravado em " + pngPath);
        }
        return 0;
    }

    private static DrawingImage LoadDrawing(string xamlPath)
    {
        using var stream = File.OpenRead(xamlPath);
        var resources = (ResourceDictionary)XamlReader.Load(stream);
        return (DrawingImage)resources["AppIconDrawing"];
    }

    // Versão de 16 e 24 px: sem os furos do conector (filho 2) e sem os analógicos (último filho do controle).
    private static void Simplify(DrawingGroup root)
    {
        var pad = (DrawingGroup)root.Children[4];
        pad.Children.RemoveAt(pad.Children.Count - 1);
        root.Children.RemoveAt(2);
    }

    private static byte[] Render(DrawingImage image, int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 160.0, size / 160.0));
            dc.DrawDrawing(image.Drawing);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    // ICONDIR (6 bytes) + uma ICONDIRENTRY (16 bytes) por imagem + os dados PNG.
    private static byte[] BuildIco(List<(int Size, byte[] Png)> images)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0);
        w.Write((ushort)1);
        w.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, png) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);
            w.Write((byte)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write((uint)png.Length);
            w.Write((uint)offset);
            offset += png.Length;
        }
        foreach (var (_, png) in images)
            w.Write(png);
        return ms.ToArray();
    }
}
