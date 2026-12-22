using System.Text;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>
/// Every call that can write, move or remove a file in the program's code is listed in <c>escritas-conhecidas.txt</c>,
/// by file and kind. A new one makes this test fail on purpose: before adding it to the list, check whether it can reach
/// the network library (a folder of the PC) and, if it can, that it passes through the one door of the library
/// (<c>ITargetFiles</c> / <c>RecycledFiles</c>, or <c>WriteRules</c>), and write it in the table of
/// <c>docs/biblioteca-de-rede.md</c>.
/// <para>
/// The honest limit: this list is made of text patterns. It sees a new kind of call or one more call of a known kind in
/// a file, but not a method already listed (a helper that writes) being called from a new place, nor a call written in a
/// form none of the patterns know. What holds those cases is the door itself: in the network library every act is
/// proved right before it is done (<c>NetworkLibrary.RequireInside</c>), and every action starts by proving the whole
/// library again (<c>NetworkLibrary.Require</c>).
/// </para>
/// </summary>
public sealed class WriteCallsTests
{
    // Each kind of call that can change a file, with the name it gets in the list. File/Directory calls are matched
    // first; the instance forms leave them out, so one call is never counted twice. Copies between spans or arrays
    // (Span.CopyTo, Array.CopyTo) are not listed: only a CopyTo whose first argument looks like a path is. A helper of the
    // program named like SomethingFile.WriteAll counts as a File call.
    private static readonly (string Kind, Regex Pattern)[] Kinds =
    [
        ("static", new(@"(?:File|Directory)\.(?:Delete|Move|Copy|Replace|Create|CreateText|AppendAll\w*|AppendText|WriteAll\w*|Set\w+|OpenWrite|Open|OpenHandle|CreateDirectory|CreateSymbolicLink)\(")),
        ("new FileStream", new(@"new FileStream\(")),
        ("FileStream = new(", new(@"\bFileStream\s+\w+\s*=\s*new\s*\(")),
        ("new(..., FileMode", new(@"\bnew\s*\([^;()]*,\s*FileMode\.")),
        ("new StreamWriter", new(@"new StreamWriter\(")),
        ("RandomAccess.Write", new(@"\bRandomAccess\.Write\w*\(")),
        ("instance", new(@"(?<!(?:File|Directory))\.(?:OpenWrite|CreateText|AppendText|MoveTo)\(")),
        (".Open(FileMode", new(@"(?<!(?:File|Directory))\.Open\(\s*FileMode")),
        (".Create()", new(@"(?<!(?:File|Directory))\.Create\(\)")),
        (".Delete()", new(@"(?<!(?:File|Directory))\.Delete\((?:true|false|recursive[^)]*)?\)")),
        (".CopyTo(path", new(@"(?<!(?:File|Directory))\.CopyTo\((?:@?""|\$""|Path\.|\w*(?:[Pp]ath|[Nn]ame|[Ff]ile|[Tt]arget)\s*[,)])")),
        ("native", new(@"\b(?:WriteFile|MoveFileExW?|MoveFileW|CopyFileW|CopyFileExW|ReplaceFileW|CreateHardLinkW?|SetFileInformationByHandle|SHFileOperationW?|DeleteFileW)\(")),
    ];

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrada acima da pasta dos testes.");
    }

    /// <summary>How many calls of each kind the text has.</summary>
    internal static Dictionary<string, int> CountIn(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (kind, pattern) in Kinds)
            foreach (Match m in pattern.Matches(text))
            {
                var key = kind is "static" or "instance" or "native" ? m.Value.TrimEnd('(') : kind;
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        return counts;
    }

    internal static List<string> Current(string root)
    {
        var rows = new List<string>();
        var src = Path.Combine(root, "src");
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("/bin/", StringComparison.Ordinal)) continue;
            var counts = CountIn(File.ReadAllText(file));
            rows.AddRange(counts.Select(c => $"{rel}\t{c.Key}\t{c.Value}"));
        }
        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    [Fact]
    public void No_new_write_appears_without_review()
    {
        var root = RepoRoot();
        var known = File.ReadAllLines(Path.Combine(root, "tests", "PS2Kit.Core.Tests", "Sharing", "escritas-conhecidas.txt"))
            .Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        var now = Current(root);
        if (known.SequenceEqual(now)) return;

        var message = new StringBuilder("As escritas do código mudaram. Confira cada uma contra a regra da biblioteca de rede ")
            .AppendLine("(docs/biblioteca-de-rede.md) e, depois, troque escritas-conhecidas.txt pela lista nova.")
            .AppendLine("Novas ou a mais: " + string.Join(" | ", now.Except(known)))
            .AppendLine("Sumiram ou a menos: " + string.Join(" | ", known.Except(now)))
            .AppendLine("Lista nova:")
            .AppendJoin(Environment.NewLine, now);
        Assert.Fail(message.ToString());
    }

    [Theory]
    [InlineData("FileStream fs = new(path, FileMode.Create);", "FileStream = new(")]
    [InlineData("using var w = new StreamWriter(path);", "new StreamWriter")]
    [InlineData("RandomAccess.Write(handle, bytes, 0);", "RandomAccess.Write")]
    [InlineData("new FileInfo(p).Open(FileMode.Create);", ".Open(FileMode")]
    [InlineData("info.Create();", ".Create()")]
    [InlineData("info.OpenWrite();", ".OpenWrite")]
    [InlineData("info.Delete();", ".Delete()")]
    [InlineData("dir.Delete(true);", ".Delete()")]
    [InlineData("dir.Delete(recursive: true);", ".Delete()")]
    [InlineData("info.MoveTo(target);", ".MoveTo")]
    [InlineData("info.CopyTo(destPath, true);", ".CopyTo(path")]
    [InlineData("info.CopyTo(Path.Combine(a, b));", ".CopyTo(path")]
    [InlineData("WriteFile(disk, buffer, n, out _, ref at);", "WriteFile")]
    [InlineData("MoveFileEx(a, b, 1);", "MoveFileEx")]
    [InlineData("CreateHardLink(a, b, 0);", "CreateHardLink")]
    [InlineData("SetFileInformationByHandle(h, 4, ref f, 1);", "SetFileInformationByHandle")]
    [InlineData("Stream FileStream = new(path, FileMode.Open);", "new(..., FileMode")]
    public void Each_form_that_writes_is_seen(string code, string kind) => Assert.Equal(1, CountIn(code).GetValueOrDefault(kind));

    [Theory]
    [InlineData("source.CopyTo(destination);")]
    [InlineData("await source.CopyToAsync(target, ct);")]
    [InlineData("span.AsSpan(0, n).CopyTo(buffer);")]
    [InlineData("json.CopyTo(framed, 4);")]
    [InlineData("File.Delete(path);")]
    public void Copies_between_streams_or_spans_are_not_listed_and_nothing_is_counted_twice(string code)
    {
        var counts = CountIn(code);
        Assert.True(counts.Values.Sum() <= 1, string.Join(", ", counts.Keys));
        Assert.DoesNotContain(counts.Keys, k => k.Contains("CopyTo", StringComparison.Ordinal));
    }
}
