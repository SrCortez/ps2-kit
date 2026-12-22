using System.Globalization;
using System.Text;
using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Client;

/// <summary>The game list as a spreadsheet file (semicolon separated, opens in Excel with the right columns).</summary>
public static class GameListCsv
{
    // A file: its numbers do not change with the language of the program (only the header does; the separator stays ";").
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>The whole text, without a BOM; <see cref="Save"/> adds it.</summary>
    public static string Build(IReadOnlyList<InstalledGame> games)
    {
        var sb = new StringBuilder();
        sb.Append(Texts.GameListCsv_Header).Append("\r\n");
        foreach (var g in games)
        {
            sb.Append(Field(g.Title)).Append(';')
              .Append(Field(g.Code is { Value: not null } c ? c.Value : "—")).Append(';')
              .Append(TypeOf(g.Storage)).Append(';')
              .Append((g.SizeBytes / 1073741824.0).ToString("0.00", Br)).Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>UTF-8 with BOM, written to a temp file next to the target and moved over it.</summary>
    public static void Save(string path, IReadOnlyList<InstalledGame> games)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir is not null) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        try
        {
            File.WriteAllText(tmp, Build(games), new UTF8Encoding(true));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static string TypeOf(GameStorage s) => s switch
    {
        GameStorage.IsoDvd => "DVD",
        GameStorage.IsoCd => "CD",
        GameStorage.Ul => "ul",
        _ => "PS1",
    };

    /// <summary>
    /// One cell. A text that starts with <c>=</c>, <c>+</c>, <c>-</c> or <c>@</c> gets an apostrophe in front, so the
    /// spreadsheet shows it as text instead of running it as a formula (the titles come from the stick being updated).
    /// </summary>
    private static string Field(string s)
    {
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@') s = "'" + s;
        return s.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
