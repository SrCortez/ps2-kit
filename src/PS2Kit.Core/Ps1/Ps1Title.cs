using System.Text;

namespace PS2Kit.Core.Ps1;

/// <summary>Reads and changes the name a PS1 game shows in OPL: the <c>title=</c> line of <c>title.cfg</c> in its APPS folder.</summary>
public static class Ps1Title
{
    private const int MaxBytes = 64;
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static string? Read(string appsFolder)
    {
        var file = Path.Combine(appsFolder, "title.cfg");
        try
        {
            if (!File.Exists(file)) return null;
            foreach (var line in File.ReadAllLines(file))
                if (IsTitleLine(line)) return line[(line.IndexOf('=') + 1)..].Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Null when the name is fine; otherwise what to tell the user.</summary>
    public static string? Check(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "Digite um nome.";
        return Encoding.UTF8.GetByteCount(Clean(title)) > MaxBytes
            ? "O nome passa do limite do OPL. Use um nome mais curto."
            : null;
    }

    /// <summary>Changes only the <c>title=</c> line (adds it first when missing); keeps the other lines and the file's line ending.</summary>
    public static void Write(string appsFolder, string title)
    {
        if (Check(title) is { } problem) throw new ArgumentException(problem);
        var file = Path.Combine(appsFolder, "title.cfg");
        if (!File.Exists(file)) throw new FileNotFoundException("Não achei o arquivo title.cfg do jogo.", file);

        var text = File.ReadAllText(file);
        var eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var newLine = "title=" + Clean(title);

        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.None).ToList();
        var index = lines.FindIndex(IsTitleLine);
        if (index >= 0) lines[index] = newLine;
        else lines.Insert(0, newLine);

        var tmp = file + ".tmp";
        try
        {
            File.WriteAllText(tmp, string.Join(eol, lines), Utf8NoBom);
            File.Move(tmp, file, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static string Clean(string title) => title.Replace("\r", "").Replace("\n", "").Trim();

    private static bool IsTitleLine(string line)
    {
        var eq = line.IndexOf('=');
        return eq > 0 && line[..eq].Trim().Equals("title", StringComparison.OrdinalIgnoreCase);
    }
}
