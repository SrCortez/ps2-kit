using System.Text;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Tests;

/// <summary>
/// Texts of the Core that reach the screen live in <c>Texts.resx</c> (and <c>Texts.en.resx</c>), never loose in the code: a loose
/// Portuguese sentence would show in the middle of the English screen. <c>textos-por-mover.txt</c> keeps, by file, how many are
/// still loose and, with a reason each, the ones that stay in the code because they are not screen text (the disk log, names
/// written on the stick, words read from other programs' files).
/// </summary>
public sealed partial class NoLiteralTextTests
{
    private const string ListName = "textos-por-mover.txt";

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrado.");
    }

    private static string CoreRoot() => Path.Combine(RepoRoot(), "src", "PS2Kit.Core");

    /// <summary>The loose texts of every file of the Core, with the ones that stay taken out. Paths with "/".</summary>
    private static Dictionary<string, List<string>> LooseTexts(IReadOnlySet<(string File, string Text)> staying)
    {
        var root = CoreRoot();
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.StartsWith("bin/") || rel.StartsWith("obj/")) continue;
            var texts = Literals.Scan(File.ReadAllText(file)).Where(Literals.LooksPortuguese)
                .Where(t => !staying.Contains((rel, Escape(t)))).ToList();
            if (texts.Count > 0) result[rel] = texts;
        }
        return result;
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n");

    private sealed record ListFile(Dictionary<string, int> ToMove, HashSet<(string File, string Text)> Staying, List<string> StayingWithoutReason);

    private static ListFile ReadList()
    {
        var toMove = new Dictionary<string, int>(StringComparer.Ordinal);
        var staying = new HashSet<(string, string)>();
        var noReason = new List<string>();
        foreach (var raw in File.ReadAllLines(Path.Combine(RepoRoot(), "tests", "PS2Kit.Core.Tests", ListName)))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            // "file | text | reason": the text may have " | " itself (the disk log does).
            var parts = line.Split(" | ");
            if (parts.Length >= 3)
            {
                staying.Add((parts[0], string.Join(" | ", parts[1..^1])));
                if (string.IsNullOrWhiteSpace(parts[^1])) noReason.Add(line);
            }
            else if (ToMoveLine().Match(line) is { Success: true } m)
                toMove[m.Groups[1].Value] = int.Parse(m.Groups[2].Value);
            else
                noReason.Add(line);
        }
        return new(toMove, staying, noReason);
    }

    [GeneratedRegex(@"^(\S+\.cs): (\d+)$")]
    private static partial Regex ToMoveLine();

    [Fact]
    public void No_file_of_the_core_has_more_loose_text_than_the_list_says()
    {
        var list = ReadList();
        var over = LooseTexts(list.Staying)
            .Where(f => f.Value.Count > list.ToMove.GetValueOrDefault(f.Key))
            .Select(f => $"{f.Key}: {f.Value.Count} (a lista diz {list.ToMove.GetValueOrDefault(f.Key)})\n    " + string.Join("\n    ", f.Value.Select(Escape)))
            .ToList();
        Assert.True(over.Count == 0,
            "Texto de tela solto no código do Core: ponha em Texts.resx e Texts.en.resx (ou, se não for texto de tela, na lista dos que ficam, com o motivo).\n"
            + string.Join("\n", over));
    }

    [Fact]
    public void The_list_has_no_number_left_over()
    {
        var list = ReadList();
        var loose = LooseTexts(list.Staying);
        var leftOver = list.ToMove.Where(e => e.Value != loose.GetValueOrDefault(e.Key)?.Count).Select(e => $"{e.Key}: {e.Value} (hoje {loose.GetValueOrDefault(e.Key)?.Count ?? 0})").ToList();
        Assert.True(leftOver.Count == 0, "Baixe o número da lista para o que sobrou:\n" + string.Join("\n", leftOver));

        var all = LooseTexts(new HashSet<(string, string)>()).SelectMany(f => f.Value.Select(t => (f.Key, Escape(t)))).ToHashSet();
        var gone = list.Staying.Where(s => !all.Contains(s)).Select(s => $"{s.File} | {s.Text}").ToList();
        Assert.True(gone.Count == 0, "Linhas da lista dos que ficam que não existem mais no código:\n" + string.Join("\n", gone));
        Assert.Empty(list.StayingWithoutReason);
    }

    /// <summary>
    /// A text of one word ("Pronto", "Formatando") does not look like a sentence, but it reaches the screen all the same when it
    /// is the stage of a job or the other side of a text of the file. Here any word with small letters counts.
    /// </summary>
    internal static IEnumerable<string> ShortScreenTexts(string code) =>
        ScreenPoint().Matches(code).Select(m => m.Groups["t"].Value).Where(t => t.Any(char.IsLower));

    [GeneratedRegex("""\b(?:Enter|Report|SetStage|Stage|Status)\s*\([^;\n]*?"(?<t>[^"\n]*)"|Texts\.\w+\s*:\s*"(?<t>[^"\n]*)"|"(?<t>[^"\n]*)"\s*:\s*Texts\.""")]
    private static partial Regex ScreenPoint();

    [Fact]
    public void Short_texts_given_to_the_screen_are_not_loose_either()
    {
        var root = CoreRoot();
        var found = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => ShortScreenTexts(File.ReadAllText(f)).Select(t => Path.GetFileName(f) + ": " + t))
            .ToList();
        Assert.Empty(found);
    }

    [Fact]
    public void No_sentence_of_the_screen_is_formatted_with_a_fixed_portuguese_culture()
    {
        // Numbers in a sentence follow the language of the screen (TextFormat.Culture): "1,5 GB" in Portuguese, "1.5 GB" in English.
        // Only the exported list of games keeps pt-BR: it is a file, made for a Portuguese spreadsheet.
        var found = Directory.EnumerateFiles(CoreRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && Path.GetFileName(f) != "GameListCsv.cs")
            .Where(f => Literals.Scan(File.ReadAllText(f)).Contains("pt-BR"))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Empty(found);
    }

    [Fact]
    public void The_short_text_check_sees_a_stage_and_the_other_side_of_a_text_of_the_file()
    {
        const string code = """
            run.Enter(FormatStage.Done, 100, "Pronto");
            var s = ownFat ? Texts.DiskFormatter_Run7 : "Formatando";
            var t = "Copiando" : Texts.Other;
            Check(Texts.DiskFormatter_Verify, p.UseGpt ? "GPT" : "MBR");
            run.Enter(FormatStage.Done, 100, Texts.DiskFormatter_Done);
            """;
        Assert.Equal(["Pronto", "Formatando", "Copiando"], ShortScreenTexts(code));
    }

    [Fact]
    public void The_scan_sees_plain_interpolated_and_verbatim_strings()
    {
        const string code = """
            // "Comentário com texto de tela não conta para nada aqui."
            /* "Nem este, que está num bloco." */
            var a = "Não consegui ler o pendrive.";
            var b = $"Faltam {count} jogos para copiar {(ok ? "agora mesmo" : "só depois")}.";
            var c = @"Pasta ""PS2 Kit"" não encontrada.";
            var d = $@"Copie para {root}\DVD antes de abrir.";
            var e = 'x';
            var f = "PS2Kit.Formatar";
            """;
        var texts = Literals.Scan(code).Where(Literals.LooksPortuguese).ToList();
        Assert.Equal(
        [
            "Não consegui ler o pendrive.",
            "Faltam {count} jogos para copiar {(ok ? \"agora mesmo\" : \"só depois\")}.",
            "só depois",
            "Pasta \"PS2 Kit\" não encontrada.",
            "Copie para {root}\\DVD antes de abrir.",
        ], texts);
    }

    /// <summary>A small reader of C# string literals: enough for this check, which only has to see the texts, not compile.</summary>
    internal static partial class Literals
    {
        private static readonly HashSet<string> CommonWords =
        [
            "de", "da", "do", "das", "dos", "não", "nao", "para", "com", "que", "um", "uma", "o", "a", "os", "as", "no", "na", "nos", "nas",
            "em", "é", "e", "se", "ou", "mais", "por", "pelo", "pela", "foi", "ser", "está", "esta", "este", "isso", "esse", "essa", "ao",
            "à", "seu", "sua", "já", "só", "sem", "quando", "como", "ainda", "tem",
        ];

        /// <summary>Three words or more with a common Portuguese word, or an accent with two words (or a long text).</summary>
        public static bool LooksPortuguese(string text)
        {
            var t = Regex.Replace(text, @"\{[^}]*\}", " ");
            var words = Regex.Matches(t, "[A-Za-zÀ-ÿ]+").Select(m => m.Value).ToList();
            if (words.Count == 0) return false;
            if (t.Any(c => "áéíóúãõâêôçÁÉÍÓÚÃÕÂÊÔÇà".Contains(c))) return words.Count >= 2 || t.Length > 12;
            return words.Count >= 3 && words.Any(w => CommonWords.Contains(w.ToLowerInvariant()));
        }

        /// <summary>Every literal, as the reader sees it, with each hole of an interpolated one written as <c>{expression}</c>.</summary>
        public static IEnumerable<string> Scan(string src)
        {
            var i = 0;
            while (i < src.Length)
            {
                if (At(src, i, "//")) { i = src.IndexOf('\n', i) is var j and >= 0 ? j : src.Length; continue; }
                if (At(src, i, "/*")) { i = src.IndexOf("*/", i + 2, StringComparison.Ordinal) is var j and >= 0 ? j + 2 : src.Length; continue; }
                if (src[i] == '\'') { i = SkipChar(src, i); continue; }
                if (LiteralStart().Match(src, i) is { Success: true, Index: var at } && at == i && (src[i] == '"' || i == 0 || !IsIdent(src[i - 1])))
                {
                    var holes = new List<string>();
                    var (text, end) = Read(src, i, holes);
                    yield return text;
                    // A text inside a hole ("{(ok ? "agora" : "depois")}") is a text of its own.
                    foreach (var inner in holes.SelectMany(Scan)) yield return inner;
                    i = end;
                    continue;
                }
                i++;
            }
        }

        private static bool IsIdent(char c) => char.IsLetterOrDigit(c) || c == '_';

        private static bool At(string s, int i, string what) => string.CompareOrdinal(s, i, what, 0, what.Length) == 0;

        private static int SkipChar(string s, int i)
        {
            var j = i + 1;
            while (j < s.Length && s[j] != '\'') j += s[j] == '\\' ? 2 : 1;
            return j + 1;
        }

        [GeneratedRegex("\\G(\\$*@?\\$*)(\"\"\"|\")")]
        private static partial Regex LiteralStart();

        private static (string Text, int End) Read(string s, int start, List<string>? holes = null)
        {
            var m = LiteralStart().Match(s, start);
            var prefix = m.Groups[1].Value;
            var interpolated = prefix.Contains('$');
            var verbatim = prefix.Contains('@');
            var i = start + m.Length;
            var text = new StringBuilder();
            if (m.Groups[2].Value == "\"\"\"")
            {
                var quotes = 3;
                while (s[i] == '"') { quotes++; i++; }
                var closing = new string('"', quotes);
                // Raw: the lines keep their indentation removed as the closing line says.
                var end = s.IndexOf(closing, i, StringComparison.Ordinal);
                var body = s[i..end];
                return (Dedent(body), end + quotes);
            }
            while (i < s.Length)
            {
                var c = s[i];
                if (c == '"')
                {
                    if (verbatim && i + 1 < s.Length && s[i + 1] == '"') { text.Append('"'); i += 2; continue; }
                    return (text.ToString(), i + 1);
                }
                if (c == '\\' && !verbatim)
                {
                    var e = s[i + 1];
                    if (e == 'u') { text.Append((char)Convert.ToInt32(s.Substring(i + 2, 4), 16)); i += 6; continue; }
                    text.Append(e switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', _ => e });
                    i += 2;
                    continue;
                }
                if (interpolated && c == '{')
                {
                    if (s[i + 1] == '{') { text.Append('{'); i += 2; continue; }
                    var (hole, after) = Hole(s, i);
                    holes?.Add(hole);
                    text.Append('{').Append(hole).Append('}');
                    i = after;
                    continue;
                }
                if (interpolated && c == '}' && s[i + 1] == '}') { text.Append('}'); i += 2; continue; }
                text.Append(c);
                i++;
            }
            return (text.ToString(), i);
        }

        private static string Dedent(string body)
        {
            var lines = body.Replace("\r\n", "\n").Split('\n');
            if (lines.Length < 2) return body;
            var indent = lines[^1];
            return string.Join("\n", lines[1..^1].Select(l => l.StartsWith(indent, StringComparison.Ordinal) ? l[indent.Length..] : l));
        }

        /// <summary>The expression of one hole, nested strings and brackets included.</summary>
        private static (string Hole, int After) Hole(string s, int open)
        {
            var depth = 0;
            var j = open;
            while (true)
            {
                var c = s[j];
                if (c == '"' || (c is '$' or '@' && LiteralStart().Match(s, j) is { Success: true, Index: var at } && at == j))
                {
                    j = Read(s, j).End;
                    continue;
                }
                if (c == '\'') { j = SkipChar(s, j); continue; }
                if (c is '(' or '{' or '[') depth++;
                else if (c is ')' or '}' or ']' && --depth == 0) return (s[(open + 1)..j], j + 1);
                j++;
            }
        }
    }
}
