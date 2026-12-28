using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PS2Kit.Core.Snes;

/// <summary>
/// The battery saves (<c>.srm</c>) of the Super Nintendo games: copies to the program's own folder and back. A save on the stick
/// is never deleted nor replaced before a copy of it is written and read back equal.
/// </summary>
public static class SnesSaves
{
    /// <summary>The largest save accepted (SRAM and BW-RAM of the cartridges stay far below it).</summary>
    public const long MaxSaveBytes = 2L * 1024 * 1024;

    /// <summary>The folder of the copies: <c>dados\saves-snes</c>, beside the cache of the program (<see cref="Cache.AppPaths"/>).</summary>
    public static string BackupDir(string dataDir) => Path.Combine(dataDir, "saves-snes");

    /// <summary>
    /// Copies every save of <paramref name="games"/> to <paramref name="backupDir"/>, each under a new name with the title and
    /// the time (an older copy is never replaced). Games without a save are skipped. The new files, in the order of the games.
    /// </summary>
    public static IReadOnlyList<string> Backup(IReadOnlyList<SnesInstalled> games, string backupDir, DateTime? now = null)
    {
        var made = new List<string>();
        foreach (var game in games)
            if (SnesOnStick.SavePathOf(game.RomPath) is { } save) made.Add(CopyVerified(save, backupDir, game.Title, now ?? DateTime.Now));
        return made;
    }

    /// <summary>
    /// Puts <paramref name="backupFile"/> back as the save of <paramref name="game"/>. The save there now is copied to
    /// <paramref name="backupDir"/> first; the new one is written beside and renamed at the end. The copy that was kept, or null
    /// when the game had no save.
    /// </summary>
    public static string? Restore(string backupFile, SnesInstalled game, string backupDir, DateTime? now = null)
    {
        var info = new FileInfo(backupFile);
        if (!info.Exists) throw new FileNotFoundException(Texts.SnesSaves_Missing, backupFile);
        if (info.Length == 0 || info.Length > MaxSaveBytes) throw new IOException(Texts.SnesSaves_NotASave);
        var bytes = File.ReadAllBytes(backupFile);
        if (!File.Exists(game.RomPath)) throw new IOException(Texts.SnesSaves_NoRom);

        var current = SnesOnStick.SavePathOf(game.RomPath);
        var kept = current is null ? null : CopyVerified(current, backupDir, game.Title, now ?? DateTime.Now);
        var target = current ?? SnesOnStick.SaveCandidates(game.RomPath).First();
        WriteReplacing(target, bytes);
        return kept;
    }

    /// <summary>
    /// Copies one save to <paramref name="backupDir"/> as <c>&lt;title&gt; - &lt;date and time&gt; - &lt;file&gt;</c> (never over
    /// another file), reads it back and compares. The path of the copy; throws when it is not equal.
    /// </summary>
    public static string CopyVerified(string save, string backupDir, string title, DateTime now)
    {
        var info = new FileInfo(save);
        if (info.Length > MaxSaveBytes) throw new IOException(Texts.SnesSaves_NotASave);
        var bytes = File.ReadAllBytes(save);
        Directory.CreateDirectory(backupDir);
        var stem = $"{SafeFilePart(title)} - {now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)} - {Path.GetFileNameWithoutExtension(save)}";
        string target;
        for (var n = 1; ; n++)
        {
            target = Path.Combine(backupDir, (n == 1 ? stem : $"{stem} ({n.ToString(CultureInfo.InvariantCulture)})") + ".srm");
            if (!File.Exists(target)) break;
        }
        var part = target + ".part";
        try
        {
            using (var s = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                s.Write(bytes);
                s.Flush(true);
            }
            File.Move(part, target, overwrite: false);
        }
        finally
        {
            if (File.Exists(part)) File.Delete(part);
        }
        if (!SHA256.HashData(File.ReadAllBytes(target)).AsSpan().SequenceEqual(SHA256.HashData(bytes)))
            throw new IOException(Texts.SnesSaves_CopyDiffers);
        return target;
    }

    /// <summary>Writes beside and renames over: the old file stays whole until the new one is complete.</summary>
    private static void WriteReplacing(string target, byte[] bytes)
    {
        var part = target + ".part";
        try
        {
            using (var s = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                s.Write(bytes);
                s.Flush(true);
            }
            Copy.WrittenCheck.VerifyBytes(part, bytes);
            File.Move(part, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(part)) File.Delete(part);
        }
    }

    /// <summary>A title fit for a file name of Windows: without the characters it refuses, at most 60 of them.</summary>
    internal static string SafeFilePart(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in title) sb.Append(bad.Contains(c) ? ' ' : c);
        var text = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (text.Length > 60) text = text[..60].TrimEnd('.', ' ');
        return text.Length == 0 ? "Jogo" : text;
    }
}
