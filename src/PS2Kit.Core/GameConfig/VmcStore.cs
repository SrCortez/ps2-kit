using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.GameConfig;

/// <summary>Lists and creates the virtual memory cards in the <c>VMC</c> folder of the stick.</summary>
/// <param name="countExtents">How many pieces a file is stored in on the disk (1 = contiguous); <c>FragmentationChecker.CountExtents</c> in the app.</param>
public sealed class VmcStore(Func<string, int> countExtents)
{
    public static string FragmentedText => Texts.VmcStore_FragmentedText;
    public static string ExistsText => Texts.VmcStore_ExistsText;
    public static string KeptCopyText => Texts.VmcStore_KeptCopyText;
    public static string ExFatText => Texts.VmcStore_ExFatText;
    public static string CreateFailedText => Texts.VmcStore_CreateFailedText;

    private const string FolderName = "VMC";
    private const int MaxNameLength = 31;

    /// <summary>The cards in <c>VMC</c>, by name. A missing folder means none.</summary>
    public IReadOnlyList<VmcEntry> List(string root)
    {
        var dir = Path.Combine(root, FolderName);
        if (!Directory.Exists(dir)) return [];
        var result = new List<VmcEntry>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.bin"))
            {
                if (!file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) continue;   // 8.3 matching can be loose
                var info = VmcImage.Read(file);
                var size = info?.SizeMb ?? (int)Math.Min(int.MaxValue, new FileInfo(file).Length / 1048576);
                result.Add(new VmcEntry(Path.GetFileNameWithoutExtension(file), size, info is not null, Fragmented(file)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the stick went away: show what was read */ }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private bool Fragmented(string file)
    {
        try { return countExtents(file) > 1; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Null when <paramref name="name"/> can be a card name (at most 31 plain characters, safe as a file name); otherwise what to tell the user.</summary>
    public static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Texts.VmcStore_NameProblem;
        if (name.Length > MaxNameLength) return Texts.VmcStore_NameProblem2;
        if (name.Any(c => c is < ' ' or > '~'))
            return Texts.VmcStore_NameProblem3;
        if (name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0)
            return Texts.VmcStore_NameProblem4;
        if (name[0] == ' ' || name[^1] == ' ') return Texts.VmcStore_NameProblem5;
        if (name[^1] == '.') return Texts.VmcStore_NameProblem6;
        if (AppNames.IsReserved(name)) return Texts.VmcStore_NameProblem7;
        return null;
    }

    /// <summary>
    /// Creates <c>VMC/&lt;name&gt;.bin</c> (written to a <c>.part</c> file and renamed). Throws <see cref="ArgumentException"/> for a bad name or size,
    /// <see cref="InvalidOperationException"/> when the card exists, and <see cref="StickEditException"/> (message ready to show) for the stick or disk.
    /// </summary>
    /// <param name="files">The door of the target; plain acts when null (a pendrive).</param>
    public async Task<VmcEntry> CreateAsync(string root, string name, int sizeMb, CancellationToken ct, Sharing.ITargetFiles? files = null)
    {
        files ??= Sharing.PermanentFiles.Instance;
        if (NameProblem(name) is { } problem) throw new ArgumentException(problem, nameof(name));
        if (Array.IndexOf(VmcImage.Sizes, sizeMb) < 0)
            throw new ArgumentException(Texts.VmcStore_CreateAsync, nameof(sizeMb));
        if (!Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);

        var dir = Path.Combine(root, FolderName);
        var path = Path.Combine(dir, name + ".bin");
        var part = path + ".part";
        var moved = false;
        try
        {
            files.CreateFolder(dir);
            if (File.Exists(path)) throw new InvalidOperationException(ExistsText);
            if (File.Exists(path + ".anterior") || File.Exists(path + ".troca")) throw new InvalidOperationException(KeptCopyText);
            await using (var fs = new FileStream(files.NewFile(part), FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.SequentialScan))
                await VmcImage.WriteAsync(fs, sizeMb, DateTime.UtcNow, ct);
            await Task.Run(() => Copy.WrittenCheck.VerifyKept(part), ct);
            files.Move(part, path);
            moved = true;
            if (countExtents(path) > 1)
            {
                TryDelete(path, files);
                throw new StickEditException(FragmentedText);
            }
            var info = VmcImage.Read(path) ?? throw new IOException("The card just written does not read back.");
            return new VmcEntry(info.Name, info.SizeMb, true, false);
        }
        catch (Exception e) when (e is Sharing.NetworkLibraryException)
        {
            TryDelete(part, files);
            throw new StickEditException(e.Message, e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(part, files);
            if (moved) TryDelete(path, files);
            if (!Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
            throw new StickEditException(e is Copy.WriteNotKeptException ? e.Message : CreateFailedText);
        }
        catch (Exception ex)
        {
            TryDelete(part, files);   // cancelled, or one of our own exceptions
            if (moved && ex is not StickEditException) TryDelete(path, files);
            throw;
        }
    }

    /// <summary>The program's own <c>.part</c> goes for good; the card just made goes through the door (Recycle Bin in the library).</summary>
    private static void TryDelete(string path, Sharing.ITargetFiles files)
    {
        try
        {
            if (path.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) files.DeletePart(path);
            else files.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* nothing more to do */ }
    }
}
