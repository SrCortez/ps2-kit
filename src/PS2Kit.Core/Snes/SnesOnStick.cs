using System.Collections.Concurrent;
using System.Security.Cryptography;
using PS2Kit.Core.Apps;

namespace PS2Kit.Core.Snes;

/// <summary>
/// A Super Nintendo game this program wrote on the stick: the title OPL shows, the full path of its <c>APPS</c> folder, the
/// emulator copy (also the key of its cover), the ROM in <c>SNES\</c> (it may be missing, when someone took it off by hand),
/// the battery save beside it (null when there is none), the size of the ROM and whether a cover is in <c>ART</c>.
/// </summary>
public sealed record SnesInstalled(string Title, string AppsFolder, string ElfName, string RomPath, string? SavePath,
    long RomBytes = 0, bool HasCover = false)
{
    /// <summary>The ROM file name in <c>SNES\</c>.</summary>
    public string RomFileName => Path.GetFileName(RomPath);
}

/// <summary>The emulator recipe and the builds of it this program knows (the only ELFs it accepts as its own launcher).</summary>
public static class SnesEmulator
{
    public const string RecipeId = "snes9x";

    /// <summary>SHA-256 (upper-case hex) of the emulator builds fixed in the recipe.</summary>
    public static IReadOnlySet<string> KnownSha256(AppRecipeSet recipes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var recipe = recipes.Apps.FirstOrDefault(a => a.Id.Equals(RecipeId, StringComparison.OrdinalIgnoreCase));
        if (recipe?.Sha256 is { Length: 64 } sha) set.Add(sha);
        if (recipe?.Tested?.Sha256 is { Length: 64 } tested) set.Add(tested);
        return set;
    }
}

/// <summary>
/// Reads the Super Nintendo games on the stick. Writes nothing. Only what matches every rule of this program counts: an
/// <c>APPS\SNES - …</c> folder whose <c>title.cfg</c> boots an <c>SN_…ELF</c> that is in the folder and is a known build of the
/// emulator, with an <c>argv1</c> of <see cref="SnesNames.ArgvPrefix"/> plus a ROM name this program writes. Anything else (a
/// folder made by hand in a similar way) is not ours: it is never listed here, changed nor deleted by this section.
/// </summary>
public static class SnesOnStick
{
    private const long MaxTitleCfgBytes = 4096;
    private const long MaxElfBytes = 32L * 1024 * 1024;

    // The emulator copy is 5 MB per game: its checksum is kept by path, size and date, so reading the stick twice costs nothing.
    private static readonly ConcurrentDictionary<(string Path, long Length, DateTime Written), string> Hashes = new();

    public static IReadOnlyList<SnesInstalled> Read(string root, IReadOnlySet<string> emulatorSha256)
    {
        var list = new List<SnesInstalled>();
        var apps = Path.Combine(root, "APPS");
        string[] dirs;
        try { dirs = Directory.Exists(apps) ? Directory.GetDirectories(apps) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return list; }
        foreach (var dir in dirs)
            if (ReadFolder(root, dir, emulatorSha256) is { } game) list.Add(game);
        return list.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The game of one <c>APPS</c> folder when it is ours by every rule; null otherwise (never throws for a bad folder).</summary>
    public static SnesInstalled? ReadFolder(string root, string dir, IReadOnlySet<string> emulatorSha256)
    {
        try
        {
            if (!Path.GetFileName(dir).StartsWith(SnesNames.FolderPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var cfg = ReadTitleCfg(Path.Combine(dir, "title.cfg"));
            if (cfg is not var (title, boot, argv1)) return null;
            if (!SnesNames.IsOurElfName(boot)) return null;
            if (!argv1.StartsWith(SnesNames.ArgvPrefix, StringComparison.Ordinal)) return null;
            var romName = argv1[SnesNames.ArgvPrefix.Length..];
            if (!SnesNames.IsOurRomName(romName)) return null;
            var elf = Path.Combine(dir, boot);
            if (!IsEmulator(elf, emulatorSha256)) return null;

            var romPath = Path.Combine(root, SnesNames.RomFolder, romName);
            var rom = new FileInfo(romPath);
            return new SnesInstalled(title, dir, boot, romPath, SavePathOf(romPath), rom.Exists ? rom.Length : 0, HasCover(root, boot));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>
    /// The battery save of a ROM: <c>&lt;name without extension&gt;.srm</c> (the Snes9x way) or <c>&lt;name&gt;.srm</c>, the first
    /// that exists; null when neither does. Which one the port writes is <b>not confirmed on a PS2</b>.
    /// </summary>
    public static string? SavePathOf(string romPath)
    {
        foreach (var candidate in SaveCandidates(romPath))
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    internal static IEnumerable<string> SaveCandidates(string romPath)
    {
        yield return Path.ChangeExtension(romPath, ".srm");
        yield return romPath + ".srm";
    }

    /// <summary>True when another ROM, on the stick or pointed at by another item, would keep its progress in the same file.</summary>
    internal static bool SharedSave(string save, string romPath, IReadOnlySet<string> inUse)
    {
        var own = Path.GetFileName(romPath);
        var others = Directory.EnumerateFiles(Path.GetDirectoryName(romPath)!).Select(f => Path.GetFileName(f)).Where(SnesRom.IsKnown)
            .Concat(inUse.Where(n => n != Unknown));
        return others.Any(n => !n.Equals(own, StringComparison.OrdinalIgnoreCase)
            && SaveCandidates(n).Contains(Path.GetFileName(save), StringComparer.OrdinalIgnoreCase));
    }

    private static bool HasCover(string root, string elf) =>
        File.Exists(Path.Combine(root, "ART", elf + "_COV.png")) || File.Exists(Path.Combine(root, "ART", elf + "_COV.jpg"));

    /// <summary>True when the file is there and is a known build of the emulator.</summary>
    internal static bool IsEmulator(string elf, IReadOnlySet<string> emulatorSha256)
    {
        var info = new FileInfo(elf);
        if (!info.Exists || info.Length > MaxElfBytes || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        var key = (info.FullName.ToUpperInvariant(), info.Length, info.LastWriteTimeUtc);
        if (!Hashes.TryGetValue(key, out var sha))
        {
            using (var f = File.OpenRead(elf)) sha = Convert.ToHexString(SHA256.HashData(f));
            Hashes[key] = sha;
        }
        return emulatorSha256.Contains(sha);
    }

    /// <summary>The <c>boot=</c> of any <c>title.cfg</c>; null when there is none or the file cannot be read.</summary>
    internal static string? ReadTitleCfgSafe(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaxTitleCfgBytes) return null;
            foreach (var line in File.ReadAllLines(file))
            {
                var eq = line.IndexOf('=');
                if (eq > 0 && line[..eq].Trim().Equals("boot", StringComparison.OrdinalIgnoreCase)) return line[(eq + 1)..].Trim();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>The three keys of a <c>title.cfg</c> this program writes; null when one is missing or the file is not plausible.</summary>
    internal static (string Title, string Boot, string Argv1)? ReadTitleCfg(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length > MaxTitleCfgBytes) return null;
        string? title = null, boot = null, argv1 = null;
        foreach (var line in File.ReadAllLines(file))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (key.Equals("title", StringComparison.OrdinalIgnoreCase)) title ??= value;
            else if (key.Equals("boot", StringComparison.OrdinalIgnoreCase)) boot ??= value;
            else if (key.Equals("argv1", StringComparison.OrdinalIgnoreCase)) argv1 ??= value;
        }
        return title is { Length: > 0 } && boot is { Length: > 0 } && argv1 is { Length: > 0 } ? (title, boot, argv1) : null;
    }

    /// <summary>In <see cref="RomsInUse"/>: a <c>title.cfg</c> could not be read, so any ROM may be in use.</summary>
    internal const string Unknown = "*";

    /// <summary>
    /// Every ROM name any <c>title.cfg</c> of <c>APPS</c> points at in a <c>SNES</c> folder (ours or not, any device), upper case.
    /// A ROM one of them uses is never deleted; <see cref="Unknown"/> is in the set when a file could not be read.
    /// </summary>
    internal static HashSet<string> RomsInUse(string root, string? except)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apps = Path.Combine(root, "APPS");
        string[] dirs;
        try { dirs = Directory.Exists(apps) ? Directory.GetDirectories(apps) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return [Unknown]; }
        foreach (var dir in dirs)
        {
            if (except is not null && string.Equals(Path.GetFullPath(dir), Path.GetFullPath(except), StringComparison.OrdinalIgnoreCase)) continue;
            var file = Path.Combine(dir, "title.cfg");
            try
            {
                if (!File.Exists(file)) continue;
                if (new FileInfo(file).Length > MaxTitleCfgBytes) { used.Add(Unknown); continue; }   // too big to read: it may use any ROM
                foreach (var line in File.ReadAllLines(file))
                {
                    var at = line.IndexOf("/" + SnesNames.RomFolder + "/", StringComparison.OrdinalIgnoreCase);
                    if (at >= 0) used.Add(line[(at + SnesNames.RomFolder.Length + 2)..].Trim());
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { used.Add(Unknown); }
        }
        return used;
    }
}
