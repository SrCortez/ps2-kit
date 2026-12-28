using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Art;

namespace PS2Kit.Core.Snes;

/// <summary>
/// One game to write: the image of the computer, the title OPL shows and, for a translation, the patch file of the computer
/// (applied to a copy in memory; the image of the computer is never changed).
/// </summary>
public sealed record SnesGame(SnesRomInfo Rom, string Title, string? PatchPath = null);

/// <summary>The stick filled up while a game was written: nothing of that game was left half-written. <c>Missing</c>: bytes to free.</summary>
public sealed class SnesFullException(string message, long missing) : IOException(message)
{
    public long Missing { get; } = missing;
}

/// <summary>
/// Writes Super Nintendo games as items of OPL's Apps list: the ROM in <c>SNES\</c>, a copy of the emulator with its own name
/// in <c>APPS\SNES - &lt;title&gt;\</c> and the <c>title.cfg</c> with <c>argv1</c> pointing at the ROM, written last. Every
/// file is written as <c>.part</c> and renamed; what a failed run created is taken away. Nothing the program did not write
/// (by every rule of <see cref="SnesOnStick"/>) is replaced or deleted: a name already used by something else makes the game
/// take the next name.
/// </summary>
public static class SnesInstaller
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>Room for the <c>title.cfg</c> and the folder of a game (one cluster each, on the largest clusters of exFAT).</summary>
    public const long PerGameExtra = 2 * 128 * 1024;

    /// <summary>Only the tests set it: opens the <c>.part</c> files (to fake a full stick).</summary>
    internal static readonly AsyncLocal<Func<string, Stream>?> CreateForTest = new();

    /// <summary>Bytes the games take on the stick: each ROM, a copy of the emulator and its <c>title.cfg</c> per game.</summary>
    public static long BytesNeeded(IEnumerable<SnesGame> games, long elfBytes) =>
        games.Sum(g => g.Rom.FileBytes + elfBytes + PerGameExtra);

    /// <param name="emulatorSha256">Builds of the emulator accepted as ours on the stick; the one of <paramref name="elfPath"/> always is.</param>
    public static async Task<SnesInstalled> InstallAsync(SnesGame game, string root, string elfPath, IProgress<double>? progress,
        CancellationToken ct, IReadOnlySet<string>? emulatorSha256 = null)
    {
        if (game.Rom.Problem is not null) throw new InvalidOperationException(game.Rom.Problem);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new DirectoryNotFoundException(Texts.SnesInstaller_NoStick);
        ct.ThrowIfCancellationRequested();
        progress?.Report(0);

        var bytes = await Task.Run(() => Data(game), ct).ConfigureAwait(false);
        var title = SnesNames.CleanTitle(game.Title);
        if (title.Length == 0) title = SnesNames.SuggestTitle(game.Rom);
        var elfSha = await Task.Run(() => Sha(elfPath), ct).ConfigureAwait(false);
        var known = new HashSet<string>(emulatorSha256 ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase) { elfSha };

        var ours = SnesOnStick.Read(root, known);
        var same = ours.FirstOrDefault(g => g.RomBytes == bytes.LongLength && SameContent(g.RomPath, bytes));

        var created = new List<string>();
        string? createdDir = null;
        try
        {
            string folder, elfName, romName;
            var romsDir = Path.Combine(root, SnesNames.RomFolder);
            if (same is not null)
            {
                // Written before (maybe with another title): the same folder, launcher and ROM; the save beside it stays.
                (folder, elfName, romName) = (same.AppsFolder, same.ElfName, same.RomFileName);
            }
            else
            {
                romName = PickRomName(game, romsDir, bytes, out var writeRom);
                elfName = SnesNames.ElfName(title, TakenElfNames(root));
                folder = PickFolder(root, SnesNames.FolderName(title));
                var argv = SnesNames.Argv1(romName);   // throws before anything is written
                _ = argv;
                if (writeRom)
                {
                    Directory.CreateDirectory(romsDir);
                    var romPath = Path.Combine(romsDir, romName);
                    await WriteNewAsync(romPath, bytes, overwrite: false, ct).ConfigureAwait(false);
                    created.Add(romPath);
                }
            }
            progress?.Report(0.5);

            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
                createdDir = folder;
            }
            var elf = Path.Combine(folder, elfName);
            if (!(File.Exists(elf) && Sha(elf).Equals(elfSha, StringComparison.OrdinalIgnoreCase)))
            {
                var elfBytes = await File.ReadAllBytesAsync(elfPath, ct).ConfigureAwait(false);
                await WriteNewAsync(elf, elfBytes, overwrite: same is not null, ct).ConfigureAwait(false);
                if (same is null) created.Add(elf);
            }
            // Last of all: OPL lists the game only once everything it opens is there.
            var cfg = $"title={title}\nboot={elfName}\nargv1={SnesNames.Argv1(romName)}\n";
            await WriteNewAsync(Path.Combine(folder, "title.cfg"), Utf8NoBom.GetBytes(cfg), overwrite: same is not null, ct).ConfigureAwait(false);
            progress?.Report(1);

            var romOnStick = Path.Combine(romsDir, romName);
            return new SnesInstalled(title, folder, elfName, romOnStick, SnesOnStick.SavePathOf(romOnStick), bytes.LongLength,
                File.Exists(Path.Combine(root, "ART", elfName + "_COV.png")));
        }
        catch (Exception e)
        {
            Undo(created, createdDir);
            if (e is IOException io && IsDiskFull(io))
            {
                var need = bytes.LongLength + new FileInfo(elfPath).Length + PerGameExtra;
                throw new SnesFullException(TextFormat.With(Texts.SnesInstaller_Full, Math.Ceiling(need / (1024.0 * 1024))), need);
            }
            throw;
        }
    }

    /// <summary>The folder the emulator lists when it opens with no game (the simple mode): <c>snes9x\roms</c>.</summary>
    public static string SimpleFolder(string root) => Path.Combine(root, "snes9x", "roms");

    /// <summary>
    /// The simple mode: only the ROM, in <see cref="SimpleFolder"/>, for the emulator's own list (the emulator itself is the
    /// Snes9x app of the catalog). Same names and rules as <see cref="InstallAsync"/>; a ROM already there with the same bytes is
    /// kept. The path of the ROM on the stick.
    /// </summary>
    public static async Task<string> InstallSimpleAsync(SnesGame game, string root, CancellationToken ct)
    {
        if (game.Rom.Problem is not null) throw new InvalidOperationException(game.Rom.Problem);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new DirectoryNotFoundException(Texts.SnesInstaller_NoStick);
        ct.ThrowIfCancellationRequested();
        var bytes = await Task.Run(() => Data(game), ct).ConfigureAwait(false);
        var dir = SimpleFolder(root);
        var name = PickRomName(game, dir, bytes, out var write);
        var path = Path.Combine(dir, name);
        if (!write) return path;
        try
        {
            Directory.CreateDirectory(dir);
            await WriteNewAsync(path, bytes, overwrite: false, ct).ConfigureAwait(false);
            return path;
        }
        catch (IOException e) when (IsDiskFull(e))
        {
            throw new SnesFullException(TextFormat.With(Texts.SnesInstaller_Full, Math.Ceiling((bytes.LongLength + PerGameExtra) / (1024.0 * 1024))),
                bytes.LongLength + PerGameExtra);
        }
    }

    /// <summary>
    /// Takes a game of this program off the stick. Its folder is checked again first (a folder that is not ours by every rule is
    /// refused). The saves beside the ROM are copied to <paramref name="saveBackupDir"/> and read back before anything goes; the
    /// ROM (and its saves) stay when another item of <c>APPS</c> points at it, and a save another ROM may also use stays. The copies of the saves that were made.
    /// </summary>
    public static Task<IReadOnlyList<string>> RemoveAsync(SnesInstalled game, string root, string saveBackupDir, IReadOnlySet<string> emulatorSha256,
        CancellationToken ct, DateTime? now = null) => Task.Run<IReadOnlyList<string>>(() =>
    {
        var current = SnesOnStick.ReadFolder(root, game.AppsFolder, emulatorSha256)
            ?? throw new IOException(Texts.SnesInstaller_NotOurs);
        var inUse = SnesOnStick.RomsInUse(root, except: current.AppsFolder);
        var keepRom = inUse.Contains(SnesOnStick.Unknown) || inUse.Contains(current.RomFileName);
        var saves = keepRom ? new List<string>() : SnesOnStick.SaveCandidates(current.RomPath)
            .Where(s => File.Exists(s) && !SnesOnStick.SharedSave(s, current.RomPath, inUse)).ToList();

        // Every save is copied and checked before the first file is deleted.
        var copies = saves.Select(s => SnesSaves.CopyVerified(s, saveBackupDir, current.Title, now ?? DateTime.Now)).ToList();
        ct.ThrowIfCancellationRequested();

        // title.cfg first: from then on OPL no longer lists the game, whatever else is left.
        File.Delete(Path.Combine(current.AppsFolder, "title.cfg"));
        File.Delete(Path.Combine(current.AppsFolder, current.ElfName));
        foreach (var part in new[] { "title.cfg.part", current.ElfName + ".part" })
        {
            var p = Path.Combine(current.AppsFolder, part);
            if (File.Exists(p)) File.Delete(p);
        }
        // A file someone else put in the folder keeps it.
        if (!Directory.EnumerateFileSystemEntries(current.AppsFolder).Any()) Directory.Delete(current.AppsFolder);
        ArtInstaller.DeleteArt(root, current.ElfName);
        if (!keepRom)
        {
            if (File.Exists(current.RomPath)) File.Delete(current.RomPath);
            foreach (var save in saves) File.Delete(save);
        }
        return copies;
    }, ct);

    /// <summary>The bytes that go to the stick: the image unchanged, or the patched copy (without copier header).</summary>
    private static byte[] Data(SnesGame game) =>
        game.PatchPath is null ? SnesRom.LoadFile(game.Rom) : RomPatch.ApplyTo(game.Rom, game.PatchPath);

    /// <summary>
    /// The ROM name in <c>SNES\</c>: the first free one (no file and no save of that name), or one holding these very bytes,
    /// which is used as it is (<paramref name="write"/> false).
    /// </summary>
    private static string PickRomName(SnesGame game, string romsDir, byte[] bytes, out bool write)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var name = SnesNames.RomFileName(game.Rom, taken, game.PatchPath is not null);
            var path = Path.Combine(romsDir, name);
            if (File.Exists(path))
            {
                if (SameContent(path, bytes))
                {
                    write = false;
                    return name;
                }
            }
            else if (!StemTaken(romsDir, name))
            {
                write = true;
                return name;
            }
            taken.Add(name);
        }
    }

    /// <summary>
    /// True when the folder has any file of that name, whatever the extension: "Jogo.sfc" and "Jogo.smc" would both keep their
    /// progress in "Jogo.srm", so they never sit side by side.
    /// </summary>
    private static bool StemTaken(string romsDir, string name)
    {
        if (!Directory.Exists(romsDir)) return false;
        var stem = Path.GetFileNameWithoutExtension(name) + ".";
        return Directory.EnumerateFiles(romsDir).Any(f => Path.GetFileName(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Every name an ELF of <c>APPS</c> or a cover of <c>ART</c> already uses: a new game never inherits a leftover cover.</summary>
    private static HashSet<string> TakenElfNames(string root)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apps = Path.Combine(root, "APPS");
        if (Directory.Exists(apps))
            foreach (var dir in Directory.GetDirectories(apps))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*.elf")) taken.Add(Path.GetFileName(file));
                if (SnesOnStick.ReadTitleCfgSafe(Path.Combine(dir, "title.cfg")) is { } boot) taken.Add(boot);
            }
        var art = Path.Combine(root, "ART");
        if (Directory.Exists(art))
            foreach (var file in Directory.EnumerateFiles(art, SnesNames.ElfPrefix + "*"))
            {
                var name = Path.GetFileName(file);
                var end = name.IndexOf(".ELF", StringComparison.OrdinalIgnoreCase);
                if (end > 0) taken.Add(name[..(end + 4)]);
            }
        return taken;
    }

    /// <summary><c>APPS\&lt;name&gt;</c>, or <c>&lt;name&gt; (2)</c>, <c>(3)</c>… : always a folder that does not exist yet.</summary>
    private static string PickFolder(string root, string name)
    {
        var apps = Path.Combine(root, "APPS");
        for (var n = 1; ; n++)
        {
            var candidate = Path.Combine(apps, n == 1 ? name : $"{name} ({n.ToString(CultureInfo.InvariantCulture)})");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    /// <summary>Writes <c>path.part</c>, flushes it to the stick and renames it; a failure leaves no <c>.part</c>.</summary>
    private static async Task WriteNewAsync(string path, byte[] bytes, bool overwrite, CancellationToken ct)
    {
        var part = path + ".part";
        if (File.Exists(part)) File.Delete(part);   // a leftover of this program's own earlier run
        try
        {
            await using (var s = CreateForTest.Value?.Invoke(part)
                ?? new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024, FileOptions.Asynchronous))
            {
                await s.WriteAsync(bytes, ct).ConfigureAwait(false);
                if (s is FileStream fs) fs.Flush(true);
                else await s.FlushAsync(ct).ConfigureAwait(false);
            }
            await Copy.WrittenCheck.VerifyBytesAsync(part, bytes, ct).ConfigureAwait(false);
            File.Move(part, path, overwrite);
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the stick is gone; nothing more to do */ }
            throw;
        }
    }

    private static void Undo(List<string> created, string? createdDir)
    {
        foreach (var file in created)
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (createdDir is null) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(createdDir, "*.part")) File.Delete(file);
            if (!Directory.EnumerateFileSystemEntries(createdDir).Any()) Directory.Delete(createdDir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsDiskFull(IOException e) => (e.HResult & 0xFFFF) is 0x70 or 0x27;

    private static bool SameContent(string path, byte[] bytes)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != bytes.LongLength) return false;
            return File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string Sha(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f));
    }
}
