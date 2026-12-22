using System.Globalization;
using System.Security.Cryptography;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Copy;

/// <summary>NewPath is the converted game file; Warning is a pt-BR message or null.</summary>
public sealed record ConvertResult(string NewPath, string? Warning);

/// <summary>What converting one game of the stick means, read before anything is written.</summary>
/// <param name="IsoBytes">Size of the disc image: the most the new file can take, in both directions.</param>
/// <param name="Problem">Why it cannot be converted whatever the free space (pt-BR); null when it can.</param>
/// <param name="NoSpace">The pt-BR "Falta espaço" text with the free space of now; null when it fits. It may fit later, once other games shrank.</param>
public sealed record StickConversion(InstalledGame Game, bool ToZso, long IsoBytes, string? Problem, string? NoSpace);

/// <summary>
/// Converts a whole game already on the stick between ISO and ZSO, in the same folder and with the same name.
/// The new file is written as <c>.part</c>, checked against the original (MD5 of the ISO bytes on both sides) and
/// renamed; only then is the original deleted. Any failure leaves the original untouched and no <c>.part</c> behind.
/// Art, config, cheats and memory cards are tied to the game code and are not touched.
/// </summary>
public static class StickConverter
{
    private const int BufferSize = 4 * 1024 * 1024;
    private static CultureInfo PtBr => TextFormat.Culture;

    public static string MismatchMessage => Texts.StickConverter_MismatchMessage;

    public static string OldFileKeptWarning => Texts.StickConverter_OldFileKeptWarning;

    /// <summary>Null when the game can be converted; otherwise a pt-BR explanation.</summary>
    public static string? WhyCannotConvert(DriveTarget target, InstalledGame game) =>
        Plan(target, game) is var plan && plan.Problem is { } problem ? problem : plan.NoSpace;

    /// <summary>Looks at one game and says what its conversion needs and why it cannot be done. Reads only.</summary>
    public static StickConversion Plan(DriveTarget target, InstalledGame game)
    {
        if (game.Storage == GameStorage.Ul) return Ul.UlToIso.Plan(target, game);
        var toZso = !Path.GetExtension(game.Path).Equals(".zso", StringComparison.OrdinalIgnoreCase);
        var problem = WhyNeverConverts(target, game, out var isoBytes);
        if (problem is not null) return new StickConversion(game, toZso, isoBytes, problem, null);
        var needed = isoBytes + CopyPlanner.SpareBytes;
        return new StickConversion(game, toZso, isoBytes, null, target.FreeBytes >= needed ? null
            : TextFormat.With(Texts.StickConverter_Plan, Gb(needed), Gb(target.FreeBytes)));
    }

    private static string? WhyNeverConverts(DriveTarget target, InstalledGame game, out long isoBytes)
    {
        isoBytes = game.SizeBytes;
        switch (game.Storage)
        {
            case GameStorage.Ps1:
                return Texts.StickConverter_WhyNeverConverts;
        }

        var ext = Path.GetExtension(game.Path).ToLowerInvariant();
        if (ext is not (".iso" or ".zso"))
            return Texts.StickConverter_WhyNeverConverts2;
        if (!IsInside(target.Root, game.Path))
            return Texts.StickConverter_WhyNeverConverts3;
        if (!File.Exists(game.Path))
            return Texts.StickConverter_WhyNeverConverts4;

        bool toZso = ext == ".iso";
        var newPath = NewPathOf(game.Path, toZso);
        if (File.Exists(newPath))
            return TextFormat.With(Texts.StickConverter_WhyNeverConverts5, Path.GetFileName(newPath));

        if (!toZso)
        {
            try
            {
                using var zso = GameSource.OpenIso(game.Path);
                isoBytes = zso.Length;
            }
            catch (InvalidZsoException e) { return e.Message; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Texts.StickConverter_WhyNeverConverts6;
            }
            if (target.FileSystem == TargetFileSystem.Fat32 && isoBytes > CopyPlanner.Fat32MaxFileBytes)
                return Texts.StickConverter_WhyNeverConverts7;
        }
        return null;
    }

    public static Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game,
        IProgress<CopyProgress>? progress, CancellationToken ct) =>
        ConvertAsync(target, game, progress, ct, null);

    /// <param name="alterReadBackMd5">Test seam: receives the MD5 read back from the new file and may change it.</param>
    internal static async Task<ConvertResult> ConvertAsync(DriveTarget target, InstalledGame game,
        IProgress<CopyProgress>? progress, CancellationToken ct, Func<string, string>? alterReadBackMd5)
    {
        // A game in parts becomes an ISO through its own path (it has no file of its own to delete).
        if (game.Storage == GameStorage.Ul) return await Ul.UlToIso.ConvertAsync(target, game, progress, ct);
        var why = WhyCannotConvert(target, game);
        if (why is not null) throw new InvalidOperationException(why);

        bool toZso = Path.GetExtension(game.Path).Equals(".iso", StringComparison.OrdinalIgnoreCase);
        var newPath = NewPathOf(game.Path, toZso);
        var tmpPath = newPath + ".part";

        try
        {
            string expectedMd5;
            if (toZso)
            {
                var maxFile = target.FileSystem == TargetFileSystem.Fat32 ? CopyPlanner.Fat32MaxFileBytes : long.MaxValue;
                await using var iso = GameSource.OpenIso(game.Path);
                expectedMd5 = (await GameCopier.WriteZsoAsync(iso, tmpPath, maxFile, progress, ct)).IsoMd5;
            }
            else
            {
                await using var zso = GameSource.OpenIso(game.Path);
                expectedMd5 = await WriteIsoAsync(zso, tmpPath, progress, ct);
            }
            ct.ThrowIfCancellationRequested();

            // Read the new file back as the ISO it holds and compare with what was read from the original.
            var actual = await Md5OfIsoAsync(tmpPath, asZso: toZso, progress, ct);
            if (alterReadBackMd5 is not null) actual = alterReadBackMd5(actual);
            if (!string.Equals(actual, expectedMd5, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(MismatchMessage);

            ct.ThrowIfCancellationRequested();
            File.Move(tmpPath, newPath);
        }
        catch
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { /* best effort */ }
            throw;
        }

        // The new file is in place and checked. Only now the original goes; if it cannot, the new one stays.
        string? warning = null;
        try { File.Delete(game.Path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { warning = OldFileKeptWarning; }

        if (target.FileSystem == TargetFileSystem.Fat32 && GameCopier.SafeCountExtents(newPath) > 1)
        {
            var fragmented = GameCopier.FragmentedWarningFor(newPath);
            warning = warning is null ? fragmented : warning + " " + fragmented;
        }
        return new ConvertResult(newPath, warning);
    }

    /// <summary>Same folder and stem, other extension (always lower case).</summary>
    private static string NewPathOf(string path, bool toZso) =>
        Path.ChangeExtension(path, toZso ? ".zso" : ".iso");

    private static bool IsInside(string root, string path)
    {
        try
        {
            var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(r, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>Writes the ISO bytes of <paramref name="iso"/> to <paramref name="destination"/> and returns their MD5 (lower-case hex).</summary>
    /// <param name="createNew">
    /// True: an existing <paramref name="destination"/> is never truncated; opening fails with an <see cref="IOException"/>
    /// (see <see cref="IsAlreadyExists"/>). False (the stick): a leftover <c>.part</c> of this program is written over.
    /// </param>
    /// <param name="created">Called once <paramref name="destination"/> was opened by this call: from then on the file is ours.</param>
    /// <param name="stage">What the progress says (joining parts reads no ZSO); null: "Descomprimindo o jogo".</param>
    internal static async Task<string> WriteIsoAsync(Stream iso, string destination, IProgress<CopyProgress>? progress, CancellationToken ct,
        bool createNew = false, Action? created = null, string? stage = null)
    {
        long total = iso.Length;
        var report = new GameCopier.ThrottledProgress(total, stage ?? Texts.StickConverter_Unpacking, progress);
        long done = 0;
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        await using var dst = new FileStream(destination, createNew ? FileMode.CreateNew : FileMode.Create, FileAccess.Write, FileShare.None,
            BufferSize, FileOptions.Asynchronous);
        created?.Invoke();
        dst.SetLength(total);   // reserve the space up front, like the copy
        await PipelinedCopy.CopyAsync(iso, dst, BufferSize, (buf, n) => md5.AppendData(buf, 0, n), n =>
        {
            done += n;
            report.Report(done);
        }, ct);
        if (done != total)
            throw new EndOfStreamException(Texts.StickConverter_WriteIsoAsync);
        dst.Flush(true);
        return Convert.ToHexStringLower(md5.GetHashAndReset());
    }

    /// <summary>The error of opening with <see cref="FileMode.CreateNew"/> a file that already exists.</summary>
    internal static bool IsAlreadyExists(IOException e) =>
        e.HResult is unchecked((int)0x80070050) or unchecked((int)0x800700B7);   // ERROR_FILE_EXISTS, ERROR_ALREADY_EXISTS

    /// <summary>
    /// MD5 of the ISO bytes of a file, read from the device and not from the Windows cache; the file is a ZSO when
    /// <paramref name="asZso"/> (the ".part" name hides the kind).
    /// </summary>
    internal static async Task<string> Md5OfIsoAsync(string path, bool asZso, IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        // Straight from the device: Windows would answer a file just written from memory, and a stick that did not keep
        // the bytes (fake or failing) would pass, with the original deleted right after.
        await using var file = new Capacity.UncachedSeekStream(path);
        await using Stream iso = asZso ? new ZsoReadStream(file, leaveOpen: true) : file;
        var report = new GameCopier.ThrottledProgress(iso.Length, Texts.StickConverter_Md5OfIsoAsync, progress);
        var buffer = new byte[BufferSize];
        long done = 0;
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        int got;
        while ((got = await iso.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            md5.AppendData(buffer, 0, got);
            done += got;
            report.Report(done);
        }
        return Convert.ToHexStringLower(md5.GetHashAndReset());
    }

    private static string Gb(long bytes) =>
        (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", PtBr);
}
