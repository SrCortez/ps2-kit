using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.Themes;

/// <param name="Name">The name in the list of the OPL, without "thm_".</param>
/// <param name="Skipped">Files that stay out: not of a kind a theme uses.</param>
/// <param name="HasJpeg">It brings JPG images, which the current OPL does not open.</param>
public sealed record ThemeCandidate(string Name, IReadOnlyList<string> Skipped, bool HasJpeg)
{
    public const string Prefix = "thm_";
    public string FolderName => Prefix + Name;

    /// <summary>Where it starts inside the package ("" or "a/b/").</summary>
    internal string Base { get; init; } = "";
}

/// <summary>
/// A zip or a folder that brings one or more OPL themes. Opening only looks: a name that tries to leave the folder refuses the whole
/// package before anything is written. Every refusal is a <see cref="StickEditException"/> that says what to do.
/// </summary>
public sealed partial class ThemePackage : IDisposable
{
    public const string ConfigName = "conf_theme.cfg";
    public const int MaxNameLength = 60;
    public const int MaxFiles = 1_000;
    public const int MaxZipEntries = 20_000;
    public const long MaxFileBytes = 16L * 1024 * 1024;
    public const long MaxThemeBytes = 64L * 1024 * 1024;
    private const int MaxFolderEntries = 5_000;
    private const int MaxFolderDepth = 4;
    private const int MaxConfigBytes = 1024 * 1024;

    private static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".cfg", ".ttf", ".otf", ".adp", ".ogg", ".wav", ".txt" };
    private static readonly string[] Packages = [".zip", ".rar", ".7z"];

    private const string BrokenZipText = "Não consegui abrir este zip; ele pode estar incompleto. Baixe de novo. Se for .rar ou .7z, extraia e use \"Instalar de uma pasta…\".";
    private const string HugeFolderText = "Esta pasta tem coisa demais para eu procurar. Escolha direto a pasta do tema, que costuma começar com thm_.";

    private sealed record Entry(string Path, long Size, Func<Stream> Open);

    private readonly ZipArchive? _zip;
    private readonly List<Entry> _entries;

    private ThemePackage(ZipArchive? zip, List<Entry> entries, string ownName)
    {
        _zip = zip;
        _entries = entries;
        Themes = Find(ownName);
    }

    /// <summary>The folder it was opened from; null for a zip.</summary>
    internal string? SourceFolder { get; private init; }

    /// <summary>One or more, by name.</summary>
    public IReadOnlyList<ThemeCandidate> Themes { get; }

    /// <summary>A .zip or a folder of this computer.</summary>
    public static ThemePackage Open(string path)
    {
        if (Directory.Exists(path)) return OpenFolder(path);
        FileStream file;
        try { file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException("Não consegui ler este arquivo. Confira se ele ainda está no lugar e tente de novo.");
        }
        return OpenZip(file, Path.GetFileName(path));
    }

    /// <summary>A zip already open; it is closed together with the package. <paramref name="zipName"/> names a theme that has no folder of its own.</summary>
    public static ThemePackage OpenZip(Stream stream, string zipName)
    {
        ZipArchive? zip = null;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxZipEntries) throw new StickEditException(HugeFolderText);
            var entries = new List<Entry>();
            foreach (var e in zip.Entries)
            {
                var name = CheckedName(e.FullName);
                if (name.EndsWith('/')) continue;
                if (e.IsEncrypted) throw new StickEditException("Este zip tem senha. Extraia no Windows e use \"Instalar de uma pasta…\".");
                entries.Add(new Entry(name, e.Length, e.Open));
            }
            return new ThemePackage(zip, entries, Path.GetFileNameWithoutExtension(zipName));
        }
        catch (Exception e)
        {
            zip?.Dispose();
            stream.Dispose();
            if (e is InvalidDataException) throw new StickEditException(BrokenZipText);
            throw;
        }
    }

    private static ThemePackage OpenFolder(string path)
    {
        var root = Path.GetFullPath(path).TrimEnd('\\', '/');
        var entries = new List<Entry>();
        var seen = 0;
        var queue = new Queue<(string Dir, string Relative, int Depth)>();
        queue.Enqueue((root, "", 0));
        try
        {
            while (queue.TryDequeue(out var at))
                foreach (var item in new DirectoryInfo(at.Dir + Path.DirectorySeparatorChar).EnumerateFileSystemInfos())
                {
                    if (++seen > MaxFolderEntries) throw new StickEditException(HugeFolderText);
                    if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;   // a link may lead anywhere
                    var name = at.Relative + item.Name;
                    if (item is FileInfo f) entries.Add(new Entry(name, f.Length, () => new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)));
                    else if (at.Depth < MaxFolderDepth) queue.Enqueue((item.FullName, name + "/", at.Depth + 1));
                }
            return new ThemePackage(null, entries, Path.GetFileName(root)) { SourceFolder = root };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException("Não consegui ler esta pasta. Confira se ela ainda está no lugar e tente de novo.");
        }
    }

    /// <summary>The name with "/" between its parts. One that tries to leave the folder, or that Windows refuses, refuses the package.</summary>
    private static string CheckedName(string raw)
    {
        var name = raw.Replace('\\', '/');
        var parts = (name.EndsWith('/') ? name[..^1] : name).Split('/');
        if (name.Contains(':') || parts.Any(p => p is "" or "." or ".."))
            throw new StickEditException("Este zip tem nomes de arquivo que tentam sair da pasta do tema, então não usei nada dele. Baixe o tema de outro lugar.");
        foreach (var part in parts)
        {
            if (StickGameEdits.IsPlainName(part) && part[^1] is not ('.' or ' ') && !Reserved().IsMatch(part)) continue;
            var shown = new string(part.Where(c => !char.IsControl(c)).Take(80).ToArray());
            throw new StickEditException($"O tema tem um arquivo com nome que o Windows não aceita: {shown}. Procure outra cópia do tema.");
        }
        return name;
    }

    private List<ThemeCandidate> Find(string ownName)
    {
        var configs = _entries.Where(e => Last(e.Path).Equals(ConfigName, StringComparison.OrdinalIgnoreCase))
            .Select(e => (Config: e, Base: e.Path[..^ConfigName.Length])).OrderBy(b => b.Base.Length);
        // The second conf_theme.cfg some themes carry (in "sound") belongs to the theme around it.
        var roots = new List<(Entry Config, string Base)>();
        foreach (var c in configs)
            if (!roots.Any(r => c.Base.StartsWith(r.Base, StringComparison.OrdinalIgnoreCase))) roots.Add(c);
        if (roots.Count == 0) throw new StickEditException(NothingText());

        var found = new List<ThemeCandidate>();
        string? notTheme = null;
        foreach (var (config, at) in roots)
        {
            var name = NameOf(at.Length == 0 ? ownName : Last(at[..^1]));
            if (!IsThemeConfig(config))
            {
                notTheme ??= name;
                continue;
            }
            if (name.Length > MaxNameLength)
                throw new StickEditException($"O nome {name} é longo demais para o OPL. Renomeie a pasta ou o zip para até {MaxNameLength} letras e tente de novo.");
            var files = FilesOf(at).ToList();
            if (files.Count > MaxFiles) throw new StickEditException($"O tema {name} tem mais de 1.000 arquivos e não foi instalado. Confira se escolheu a pasta certa.");
            if (found.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            found.Add(new ThemeCandidate(name, files.Where(f => !IsThemeFile(f.Path)).Select(f => Last(f.Path)).ToList(),
                files.Any(f => Path.GetExtension(f.Path).ToLowerInvariant() is ".jpg" or ".jpeg")) { Base = at });
        }
        if (found.Count == 0) throw new StickEditException($"O arquivo {ConfigName} de {notTheme} não descreve um tema do OPL. Baixe o tema de novo.");
        return found.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private string NothingText()
    {
        if (_zip is null) return $"Esta pasta não tem um tema do OPL: não achei o arquivo {ConfigName}. Escolha a pasta do tema, que costuma começar com thm_.";
        var inner = _entries.FirstOrDefault(e => Packages.Contains(Path.GetExtension(e.Path), StringComparer.OrdinalIgnoreCase));
        return inner is null
            ? $"Este zip não é um tema do OPL: não achei o arquivo {ConfigName}. Confira se baixou o arquivo certo."
            : $"Dentro deste zip há outro pacote ({Last(inner.Path)}). Extraia no Windows e escolha o que está dentro.";
    }

    private static string NameOf(string folder)
    {
        var name = folder.StartsWith(ThemeCandidate.Prefix, StringComparison.OrdinalIgnoreCase) ? folder[ThemeCandidate.Prefix.Length..] : folder;
        name = name.Trim();
        return name.Length == 0 ? "Tema" : name;
    }

    private static string Last(string path) => path[(path.LastIndexOf('/') + 1)..];
    private static bool IsThemeFile(string path) => Kinds.Contains(Path.GetExtension(path));
    private IEnumerable<Entry> FilesOf(string at) => _entries.Where(e => e.Path.StartsWith(at, StringComparison.OrdinalIgnoreCase));

    private static bool IsThemeConfig(Entry config)
    {
        using var s = config.Open();
        return LooksLikeTheme(s);
    }

    /// <summary>At least one line only a theme has. Lines that make no sense are no error: the OPL skips them too.</summary>
    internal static bool LooksLikeTheme(Stream config)
    {
        var buffer = new byte[MaxConfigBytes];
        var read = config.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        return ThemeLine().IsMatch(Encoding.Latin1.GetString(buffer, 0, read));
    }

    /// <summary>The sizes the package declares, summed: for the free space and the progress only (a zip may lie).</summary>
    public long DeclaredBytes(ThemeCandidate theme) => FilesOf(theme.Base).Where(e => IsThemeFile(e.Path)).Sum(e => e.Size);

    /// <summary>Copies the theme into a folder that does not exist yet, counting the bytes that really come out. Who calls cleans up after a failure.</summary>
    public void CopyTo(ThemeCandidate theme, string newFolder, IProgress<double>? progress, CancellationToken ct)
    {
        if (Directory.Exists(newFolder)) throw new InvalidOperationException("A pasta de destino do tema já existe.");
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(newFolder);
        var expected = Math.Max(1, DeclaredBytes(theme));
        long total = 0, done = 0;
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in FilesOf(theme.Base).Where(e => IsThemeFile(e.Path)))
        {
            ct.ThrowIfCancellationRequested();
            var relative = e.Path[theme.Base.Length..];
            if (!taken.Add(relative)) continue;
            var to = StickGameEdits.Inside(newFolder, Path.Combine(newFolder, relative))
                ?? throw new InvalidOperationException("O arquivo do tema sairia da pasta dele.");
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            try
            {
                using var from = e.Open();
                CopyCapped(from, to, ref total, theme.Name, n => progress?.Report(Math.Min(0.99, (double)(done += n) / expected)), ct);
            }
            catch (InvalidDataException) { throw new StickEditException(BrokenZipText); }
        }
        progress?.Report(1);
    }

    internal static void CopyCapped(Stream from, string to, ref long total, string themeName, Action<long> copied, CancellationToken ct)
    {
        using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long file = 0;
        int read;
        while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            file += read;
            total += read;
            if (file > MaxFileBytes)
                throw new StickEditException($"O tema {themeName} tem um arquivo de mais de 16 MB e não foi instalado. Temas do OPL costumam ter até 10 MB no total; confira se escolheu o certo.");
            if (total > MaxThemeBytes)
                throw new StickEditException($"O tema {themeName} passa de 64 MB e não foi instalado. Temas do OPL costumam ter até 10 MB; confira se escolheu o certo.");
            output.Write(buffer, 0, read);
            copied(read);
        }
    }

    public void Dispose() => _zip?.Dispose();

    [GeneratedRegex(@"^\s*(?:(?:main|info|appsMain|appsInfo)[0-9]+\s*:|(?:use_default|bg_color|text_color|ui_text_color|sel_text_color|default_font)\s*=)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex ThemeLine();

    [GeneratedRegex(@"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\..*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Reserved();
}
