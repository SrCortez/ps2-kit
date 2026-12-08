using System.Text;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.GameConfig;

/// <summary>One cheat: a name and its raw codes, each normalized to <c>XXXXXXXX YYYYYYYY</c>.</summary>
public sealed record Cheat(string Name, IReadOnlyList<string> Codes);

/// <summary>Result of reading a cheat text. <paramref name="Ignored"/> counts name lines that were discarded.</summary>
public sealed record CheatParse(IReadOnlyList<Cheat> Cheats, int Ignored);

/// <summary>Reads and writes the OPL cheat file (<c>CHT/&lt;startup&gt;.cht</c>), following OPL's own parsing rules.</summary>
public static class CheatFile
{
    public const int MaxCheats = 250;
    /// <summary>OPL loads at most this many code lines among the cheats switched ON; a file may hold more (not a save blocker).</summary>
    public const int MaxCodeLines = 255;
    public const int MaxName = 128;

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex Hex16 = new("^[0-9A-Fa-f]{16}$", RegexOptions.Compiled);

    public static CheatParse Parse(string text)
    {
        var cheats = new List<(string Name, List<string> Codes)>();
        var ignored = 0;
        string? pending = null;   // last name that has not received a code yet
        var pendingIsTitle = false; // the pending line is the game title ("Nome /ID SLUS_123.45"): never a loss to report
        var open = false;         // the last cheat in the list still accepts more codes

        foreach (var raw in text.Split('\n'))
        {
            var line = Cut(raw.Replace("\r", "")).Trim();
            if (line.Length == 0) continue;
            var digits = line.Replace(" ", "");
            if (Hex16.IsMatch(digits))
            {
                var code = Normalize(digits);
                if (pending is not null)
                {
                    cheats.Add((pending, [code]));
                    pending = null;
                    pendingIsTitle = false;
                    open = true;
                }
                else if (open) cheats[^1].Codes.Add(code);
                // a code before any name belongs to no cheat and is skipped
            }
            else
            {
                if (pending is not null && !pendingIsTitle) ignored++;
                pending = line;
                pendingIsTitle = IsTitle(line);
                open = false;
            }
        }
        if (pending is not null && !pendingIsTitle) ignored++;
        return new CheatParse([.. cheats.Select(c => new Cheat(c.Name, c.Codes))], ignored);
    }

    /// <summary>Null when the list can be written; otherwise a pt-BR message naming the bad cheat and what to do.</summary>
    public static string? Problem(IReadOnlyList<Cheat> cheats)
    {
        if (cheats.Count > MaxCheats)
            return $"São {cheats.Count} cheats e o OPL aceita no máximo {MaxCheats}. Tire algumas cheats da lista.";
        for (var i = 0; i < cheats.Count; i++)
        {
            var c = cheats[i];
            var name = c.Name.Trim();
            var who = $"Cheat {i + 1} ({name})";
            if (name.Length == 0) return $"{who}: o nome está vazio. Escreva um nome para a cheat.";
            if (name.Contains('#') || name.Contains("//", StringComparison.Ordinal))
                return $"{who}: o nome não pode ter # nem //. Tire esses sinais do nome.";
            if (name.Contains('\n') || name.Contains('\r'))
                return $"{who}: o nome tem uma quebra de linha. Escreva o nome em uma linha só.";
            if (Hex16.IsMatch(name.Replace(" ", "")))
                return $"{who}: o nome parece um código (16 dígitos de 0 a 9 e A a F) e o OPL leria como código. Escreva um nome com letras.";
            if (name.Length > MaxName)
                return $"{who}: o nome tem {name.Length} letras e o máximo é {MaxName}. Encurte o nome.";
            if (c.Codes.Count == 0) return $"{who}: não tem nenhum código. Acrescente um código ou tire a cheat.";
            foreach (var code in c.Codes)
                if (!Hex16.IsMatch(code.Replace(" ", "")))
                    return $"{who}: o código \"{code}\" não é válido. Use 16 dígitos de 0 a 9 e A a F, como 10B8DAFA 00003F00.";
        }
        return null;
    }

    /// <summary>Builds the file: a title line, the Mastercode first, then the cheats in the given order. CRLF, UTF-8 without BOM.</summary>
    public static byte[] ToBytes(string title, string code, IReadOnlyList<Cheat> cheats)
    {
        var sb = new StringBuilder();
        sb.Append('"').Append(CleanTitle(title).Trim()).Append(" /ID ").Append(code).Append("\"\r\n");
        foreach (var c in cheats.Where(c => IsMaster(c.Name)).Concat(cheats.Where(c => !IsMaster(c.Name))))
        {
            sb.Append(c.Name.Trim()).Append("\r\n");
            foreach (var k in c.Codes) sb.Append(Normalize(k.Replace(" ", ""))).Append("\r\n");
        }
        return new UTF8Encoding(false).GetBytes(sb.ToString());
    }

    /// <summary>True for the names OPL treats as the always-on master code.</summary>
    public static bool IsMaster(string name)
    {
        var n = Spaces.Replace(name.Trim(), " ").ToLowerInvariant();
        return n is "mastercode" or "master code" or "enable code (must be on)";
    }

    private static string Normalize(string digits16) => (digits16[..8] + " " + digits16[8..]).ToUpperInvariant();

    // The title line OPL expects on top ("God Hand /ID SLUS_215.03"); the program writes its own, so it is not counted as lost.
    private static bool IsTitle(string line) => line.Length >= 2 && line[0] == '"' && line[^1] == '"';

    // OPL drops everything from the first '#' or '//' on a line.
    private static string Cut(string line)
    {
        var cut = line.Length;
        var h = line.IndexOf('#');
        if (h >= 0) cut = h;
        var s = line.IndexOf("//", StringComparison.Ordinal);
        if (s >= 0 && s < cut) cut = s;
        return line[..cut];
    }

    // In the title the comment signs become spaces instead of cutting the line.
    private static string CleanTitle(string title) => title.Replace("//", " ").Replace('#', ' ');
}
