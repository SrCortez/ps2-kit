using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

/// <summary>
/// Lists the PS1 games of a folder (.cue + .bin, .zip with a .cue inside, ready .vcd), grouping the discs of one game
/// and remembering what it already read so a second pass is quick.
/// </summary>
public sealed partial class Ps1Library(string indexFile, Func<string, GameCode?>? readCode = null)
{
    private const int FormatVersion = 1;
    private const int MaxDiscs = 4;
    private readonly Func<string, GameCode?> _readCode = readCode ?? DefaultReadCode;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private const string MissingCue = "Falta o arquivo .cue deste jogo. Coloque o .cue junto do .bin.";
    private const string Packed = "Este formato ainda não é aceito. Extraia o arquivo e deixe o .cue e os .bin na pasta.";
    private const string Chd = "Este formato (.chd) ainda não é aceito. Converta o jogo para .cue e .bin e deixe os arquivos na pasta.";
    private const string IsoImg = "Imagens .iso e .img de PS1 ainda não são aceitas. Converta o jogo para .cue e .bin e deixe os arquivos na pasta.";
    private const string BadVcd = "Este .vcd não está no formato que o PS2 espera. Converta o jogo de novo a partir do .cue e dos .bin.";
    private const string BadZip = "Não consegui abrir este .zip. Confira se o arquivo está inteiro ou baixe de novo.";
    private const string Locked = "Não consegui abrir este arquivo. Feche outros programas que possam estar usando o arquivo e atualize a lista.";
    private const string Unreadable = "Não consegui ler este arquivo. Confira se ele está inteiro ou copie de novo.";

    private sealed record BinStamp(string Path, long Size, DateTime ModifiedUtc);

    /// <summary>
    /// What was read from one .cue, .zip or .vcd. <see cref="CodeFile"/> is the file the game code is read from
    /// (the first data BIN or the VCD; null for a zip). <see cref="Bins"/> are the files a CUE uses.
    /// </summary>
    private sealed record Entry(string Path, Ps1SourceKind Kind, long Size, DateTime ModifiedUtc, long VcdBytes,
        string? CodeFile, bool CodeRead, string? Code, string? Problem, List<BinStamp>? Bins);
    private sealed record Saved(int Version, string Folder, List<Entry> Files);

    [GeneratedRegex(@"^\s*FILE\s+(?:""(?<n>[^""]*)""|(?<n>\S+))", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex LooseFileLine();

    public Task<IReadOnlyList<Ps1Game>> LoadAsync(string folder, IProgress<(int Done, int Total)>? progress,
        CancellationToken ct) => Task.Run(() => Load(folder, progress, ct), ct);

    private IReadOnlyList<Ps1Game> Load(string folder, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException(
                $"Não achei a pasta dos jogos de PS1 ({folder}). Conecte a unidade ou escolha a pasta de novo em Configurações.");

        var known = ReadSaved(folder);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var all = new DirectoryInfo(folder).EnumerateFiles("*", options).ToList();
        var sources = all.Where(f => KindOf(f.Extension) is not null).ToList();

        var entries = new List<Entry>(sources.Count);
        var transient = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int done = 0;
        progress?.Report((0, sources.Count));
        foreach (var f in sources)
        {
            ct.ThrowIfCancellationRequested();
            entries.Add(known.TryGetValue(f.FullName, out var e) && StillValid(e, f) ? e : Read(f, transient));
            progress?.Report((++done, sources.Count));
        }

        var result = new List<Ps1Game>();
        var groups = entries.GroupBy(
            e => Path.GetDirectoryName(e.Path) + "|" + Ps1Names.BaseName(Path.GetFileNameWithoutExtension(e.Path)),
            StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            var discs = group.OrderBy(e => Ps1Names.DiscNumber(Path.GetFileNameWithoutExtension(e.Path)))
                .ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList();
            discs[0] = WithCode(discs[0]);
            var index = entries.FindIndex(e => e.Path == discs[0].Path);
            entries[index] = discs[0];
            result.Add(ToGame(discs));
        }

        // Files a CUE points to (BINs, or an .img used as BIN) are part of that game, not rows of their own.
        var used = new HashSet<string>(entries.SelectMany(e => e.Bins ?? []).Select(b => b.Path), StringComparer.OrdinalIgnoreCase);
        foreach (var f in all)
        {
            if (used.Contains(f.FullName)) continue;
            var problem = f.Extension.ToLowerInvariant() switch
            {
                ".bin" => MissingCue,
                ".7z" or ".rar" => Packed,
                ".chd" => Chd,
                ".iso" or ".img" => IsoImg,
                _ => null,
            };
            if (problem is not null) result.Add(Unusable(f.FullName, problem));
        }

        Save(folder, entries.Where(e => !transient.Contains(e.Path)).ToList());
        return result.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static Ps1SourceKind? KindOf(string extension) => extension.ToLowerInvariant() switch
    {
        ".cue" => Ps1SourceKind.Cue,
        ".zip" => Ps1SourceKind.Zip,
        ".vcd" => Ps1SourceKind.Vcd,
        _ => null,
    };

    private static GameCode? DefaultReadCode(string path) =>
        path.EndsWith(".vcd", StringComparison.OrdinalIgnoreCase) ? Ps1Code.FromVcd(path) : Ps1Code.FromBin(path);

    /// <summary>
    /// A saved entry is reused when the file did not change. A CUE also needs its BINs unchanged, and a CUE with a
    /// problem is read again (it is cheap, and the missing BIN may have arrived).
    /// </summary>
    private static bool StillValid(Entry e, FileInfo f)
    {
        if (e.Size != f.Length || e.ModifiedUtc != f.LastWriteTimeUtc) return false;
        if (e.Kind != Ps1SourceKind.Cue) return true;
        if (e.Problem is not null) return false;
        foreach (var b in e.Bins ?? [])
        {
            var bi = new FileInfo(b.Path);
            if (!bi.Exists || bi.Length != b.Size || bi.LastWriteTimeUtc != b.ModifiedUtc) return false;
        }
        return true;
    }

    private static Entry Read(FileInfo f, HashSet<string> transient)
    {
        var kind = KindOf(f.Extension)!.Value;
        var empty = new Entry(f.FullName, kind, f.Length, f.LastWriteTimeUtc, 0, null, false, null, null, null);
        try
        {
            return kind switch
            {
                Ps1SourceKind.Cue => ReadCue(empty),
                Ps1SourceKind.Zip => ReadZip(empty),
                _ => ReadVcd(empty),
            };
        }
        catch (InvalidDataException) when (kind == Ps1SourceKind.Zip)
        {
            return empty with { Problem = BadZip };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Possibly a locked file: show the problem now but read it again next time.
            transient.Add(f.FullName);
            return empty with { Problem = Locked };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return empty with { Problem = Unreadable };
        }
    }

    private static Entry ReadCue(Entry e)
    {
        var folder = Path.GetDirectoryName(e.Path)!;
        var text = File.ReadAllText(e.Path);
        CueSheet cue;
        try
        {
            cue = CueParser.Parse(text);
        }
        catch (Ps1FormatException x)
        {
            // Still claim the BINs it names, so they are not listed as "missing .cue".
            var named = LooseFileLine().Matches(text).Select(m => CueParser.Resolve(folder, m.Groups["n"].Value))
                .OfType<string>().Select(Stamp).ToList();
            return e with { Problem = x.Message, Bins = named };
        }

        var bins = new List<BinStamp>(cue.Files.Count);
        string? missing = null;
        foreach (var name in cue.Files)
        {
            var path = CueParser.Resolve(folder, name);
            if (path is null) missing ??= name;
            else bins.Add(Stamp(path));
        }
        if (missing is not null)
            return e with { Problem = $"Falta o arquivo \"{missing}\" deste jogo. Coloque todos os .bin junto do .cue.", Bins = bins };

        try
        {
            VcdHeader.Build(cue, bins.Select(b => b.Size).ToList());
        }
        catch (Ps1FormatException x)
        {
            return e with { Problem = x.Message, Bins = bins };
        }
        return e with
        {
            VcdBytes = VcdHeader.Size + bins.Sum(b => b.Size),
            CodeFile = bins[cue.Tracks[0].FileIndex].Path,
            Bins = bins,
        };
    }

    private static BinStamp Stamp(string path)
    {
        var fi = new FileInfo(path);
        return new BinStamp(fi.FullName, fi.Length, fi.LastWriteTimeUtc);
    }

    private static Entry ReadZip(Entry e)
    {
        using var zip = ZipFile.OpenRead(e.Path);
        (CueSheet Cue, List<ZipArchiveEntry> Bins)? game;
        try
        {
            game = Ps1Zip.FindGame(zip);
        }
        catch (Ps1FormatException x)
        {
            return e with { Problem = x.Message };
        }
        if (game is not { } found) return e with { Problem = Ps1Zip.WithoutGame };

        var sizes = found.Bins.Select(b => b.Length).ToList();
        try
        {
            VcdHeader.Build(found.Cue, sizes);
        }
        catch (Ps1FormatException x)
        {
            return e with { Problem = x.Message };
        }
        // The code inside a zip is read only while writing, so the list stays quick.
        return e with { VcdBytes = VcdHeader.Size + sizes.Sum() };
    }

    private static Entry ReadVcd(Entry e)
    {
        var head = new byte[0x410];
        using var fs = new FileStream(e.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var n = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return VcdHeader.LooksValid(head.AsSpan(0, n), fs.Length)
            ? e with { VcdBytes = fs.Length, CodeFile = e.Path }
            : e with { Problem = BadVcd };
    }

    /// <summary>Reads the game code of disc 1 once; the result (even "no code") is remembered in the index.</summary>
    private Entry WithCode(Entry e)
    {
        if (e.Problem is not null || e.CodeFile is null || e.CodeRead) return e;
        try
        {
            return e with { CodeRead = true, Code = _readCode(e.CodeFile)?.Value };
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            return e; // try again next time
        }
        catch (Exception x) when (x is not OperationCanceledException)
        {
            return e with { CodeRead = true };
        }
    }

    private static Ps1Game ToGame(List<Entry> discs)
    {
        var first = discs[0];
        var name = Ps1Names.BaseName(Path.GetFileNameWithoutExtension(first.Path));
        var list = discs.Select(d => new Ps1Disc(Ps1Names.DiscNumber(Path.GetFileNameWithoutExtension(d.Path)),
            d.Kind, d.Path, d.VcdBytes, d.ModifiedUtc)).ToList();
        var problem = GroupProblem(list) ?? discs.Select(d => d.Problem).FirstOrDefault(p => p is not null);
        var code = GameCode.TryParse(first.Code, out var c) ? c : (GameCode?)null;
        return new Ps1Game(first.Path, name, Ps1Names.OplTitle(name), list, code, problem);
    }

    private static string? GroupProblem(List<Ps1Disc> discs)
    {
        if (discs.Count > MaxDiscs)
            return $"Este jogo tem {discs.Count} discos, e o PS2 só abre jogos de PS1 com até {MaxDiscs} discos. Ele não pode ir para o pendrive.";
        var dup = discs.GroupBy(d => d.Number).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
            return $"Há mais de um arquivo para o disco {dup.Key} deste jogo. Deixe só um deles na pasta.";
        for (var n = 1; n <= discs[^1].Number; n++)
        {
            if (discs.All(d => d.Number != n))
                return $"Falta o disco {n} deste jogo. Coloque todos os discos na mesma pasta, com \"(Disc N)\" no nome.";
        }
        return null;
    }

    private static Ps1Game Unusable(string path, string problem)
    {
        var name = Ps1Names.BaseName(Path.GetFileNameWithoutExtension(path));
        return new Ps1Game(path, name, Ps1Names.OplTitle(name), [], null, problem);
    }

    private Dictionary<string, Entry> ReadSaved(string folder)
    {
        var map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(indexFile)) return map;
            var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(indexFile));
            if (saved is null || saved.Version != FormatVersion || saved.Files is null ||
                !string.Equals(saved.Folder, folder, StringComparison.OrdinalIgnoreCase))
                return map;
            // An empty entry (a file edited by hand) is skipped: its file is simply read from the disk again.
            foreach (var e in saved.Files)
                if (e is not null && !string.IsNullOrEmpty(e.Path)) map[e.Path] = e;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            map.Clear();
        }
        return map;
    }

    private void Save(string folder, List<Entry> entries)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(indexFile));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = indexFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Saved(FormatVersion, folder, entries), Options));
            File.Move(tmp, indexFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The index is only a speed-up; failing to save it must not block the screen.
        }
    }
}
