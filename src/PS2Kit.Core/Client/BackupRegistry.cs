using System.Text;
using System.Text.Json;

namespace PS2Kit.Core.Client;

/// <summary>One backup this program made, as listed in <c>dados\backups.json</c>.</summary>
/// <param name="Games">Games in the backup (from the plan when added; the folder's manifest is the authority).</param>
public sealed record BackupEntry(string Id, string Folder, DateTime CreatedUtc, string StickLabel, int Games, long SizeBytes)
{
    /// <summary>The job that still needs this backup; null when no job is using it.</summary>
    public string? JobId { get; init; }

    /// <summary>
    /// Something that was on the stick did not come back to the stick and exists only in this backup: the cleanup must
    /// never offer it. False in lists written before this field existed.
    /// </summary>
    public bool HasUnrestored { get; init; }
}

/// <summary>What a cleanup did.</summary>
public sealed record BackupCleanupResult(int Deleted, long FreedBytes, IReadOnlyList<ItemFailure> NotDeleted);

/// <summary>The list, in <c>dados</c>, of the backups this program made.</summary>
public sealed class BackupRegistry(string file)
{
    public const string ParentFolder = BackupWriter.ParentFolder;
    public static readonly TimeSpan MinAge = TimeSpan.FromDays(1);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Adds the entry (replacing one with the same <see cref="BackupEntry.Id"/>).</summary>
    public void Add(BackupEntry e)
    {
        var list = Read().Where(x => x.Id != e.Id).ToList();
        list.Add(e);
        Write(list);
    }

    /// <summary>Says no job uses the backup <paramref name="id"/> any more. Never touches the folder.</summary>
    public void ClearJob(string id)
    {
        var list = Read().ToList();
        if (!list.Any(x => x.Id == id && x.JobId is not null)) return;
        Write(list.Select(x => x.Id == id ? x with { JobId = null } : x).ToList());
    }

    /// <summary>Marks the backup <paramref name="id"/> as holding something that did not come back (see <see cref="BackupEntry.HasUnrestored"/>).</summary>
    public void MarkUnrestored(string id)
    {
        var list = Read().ToList();
        if (!list.Any(x => x.Id == id && !x.HasUnrestored)) return;
        Write(list.Select(x => x.Id == id ? x with { HasUnrestored = true } : x).ToList());
    }

    /// <summary>
    /// Folders of the backups that still hold something needed: a job is using them, or something that was on the stick did
    /// not come back. The disks they are in must not be formatted. Empty when the list cannot be read.
    /// </summary>
    public IReadOnlyList<string> FoldersStillNeeded()
    {
        try
        {
            return Entries().Where(e => (e.JobId is not null || e.HasUnrestored) && !string.IsNullOrWhiteSpace(e.Folder))
                .Select(e => e.Folder).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The backups the cleanup may offer: folder present (drive connected) under <see cref="ParentFolder"/>, with this
    /// program's record of the same id, at least <see cref="MinAge"/> old, no job, not the active job and nothing
    /// unrestored. Games and size come from the folder's record. Entries whose folder is absent stay in the list.
    /// </summary>
    public IReadOnlyList<BackupEntry> ReadyForCleanup(DateTime utcNow, string? activeJobId)
    {
        var result = new List<BackupEntry>();
        foreach (var e in Entries())
        {
            if (activeJobId is not null && e.JobId == activeJobId) continue;
            var (manifest, _) = Check(e, e, utcNow);
            if (manifest is null) continue;
            result.Add(e with { Games = GamesOf(manifest), SizeBytes = SizeOf(manifest) });
        }
        return result;
    }

    /// <summary>
    /// Deletes the chosen backups, checking everything again for each one against the current list and folder. What
    /// does not pass is reported in <see cref="BackupCleanupResult.NotDeleted"/> and left untouched.
    /// </summary>
    public BackupCleanupResult Delete(IReadOnlyList<BackupEntry> chosen, DateTime? utcNow = null)
    {
        int deleted = 0;
        long freed = 0;
        var failures = new List<ItemFailure>();
        foreach (var c in chosen)
        {
            var name = string.IsNullOrWhiteSpace(c.StickLabel) ? c.Id : $"{c.StickLabel} ({c.CreatedUtc.ToLocalTime():dd/MM/yyyy HH:mm})";
            var current = Entries().FirstOrDefault(x => x.Id == c.Id);
            if (current is null)
            {
                failures.Add(new ItemFailure(name, Texts.BackupRegistry_Delete));
                continue;
            }
            var (manifest, why) = Check(c, current, utcNow ?? DateTime.UtcNow);
            if (manifest is null)
            {
                failures.Add(new ItemFailure(name, why!));
                continue;
            }
            try
            {
                long size = SizeOf(manifest);
                Directory.Delete(current.Folder, recursive: true);
                Write(Read().Where(x => x.Id != c.Id).ToList());
                deleted++;
                freed += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add(new ItemFailure(name, Texts.BackupRegistry_Delete2));
            }
        }
        return new BackupCleanupResult(deleted, freed, failures);
    }

    /// <summary>The folder's manifest when everything allows deleting; otherwise null and the reason.</summary>
    private static (BackupManifest? Manifest, string? Why) Check(BackupEntry asked, BackupEntry current, DateTime utcNow)
    {
        if (asked.Folder != current.Folder)
            return (null, Texts.BackupRegistry_Check);
        if (current.JobId is not null)
            return (null, Texts.BackupRegistry_Check2);
        if (current.HasUnrestored)
            return (null, Texts.BackupRegistry_Check3);
        if (current.CreatedUtc > utcNow - MinAge)
            return (null, Texts.BackupRegistry_Check4);
        string full;
        try { full = Path.GetFullPath(current.Folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return (null, Texts.BackupRegistry_Check5);
        }
        var parentPath = Path.GetDirectoryName(full);
        if (parentPath is null || !string.Equals(Path.GetFileName(parentPath), ParentFolder, StringComparison.OrdinalIgnoreCase))
            return (null, TextFormat.With(Texts.BackupRegistry_Check6, ParentFolder));
        try
        {
            if (!Directory.Exists(full))
                return (null, Texts.BackupRegistry_Check7);
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(parentPath) & FileAttributes.ReparsePoint) != 0)
                return (null, Texts.BackupRegistry_Check8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (null, Texts.BackupRegistry_Check9);
        }
        var m = BackupWriter.ReadManifest(full);
        if (m is null || m.Id != current.Id)
            return (null, Texts.BackupRegistry_Check10);
        return (m, null);
    }

    private static int GamesOf(BackupManifest m) => m.Items.Count(i => i.Kind == BackupItemKind.Game);

    private static long SizeOf(BackupManifest m) => m.Items.Sum(i => i.Files.Sum(f => f.SizeBytes));

    /// <summary>
    /// Every entry, for looking only: empty when the list does not exist or cannot be opened right now (so nothing is
    /// offered for cleanup). Whoever is going to save the list uses <see cref="Read"/>, which never hides that.
    /// </summary>
    internal IReadOnlyList<BackupEntry> Entries()
    {
        try { return Read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// Every entry, before a change. A list that cannot be opened throws (<see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/>): saving then would erase the old records. A list that opens but is
    /// not ours any more is set aside as <c>backups.ilegivel.json</c> (kept for inspection, never written over) and
    /// the list starts empty; the backups it named are simply never offered by the cleanup.
    /// </summary>
    private IReadOnlyList<BackupEntry> Read()
    {
        if (!File.Exists(file)) return [];
        var text = File.ReadAllText(file, Encoding.UTF8);
        try
        {
            var list = JsonSerializer.Deserialize<List<BackupEntry>>(text, Json);
            if (list is not null && list.All(x => x is not null)) return list;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
        }
        SetAside();
        return [];
    }

    /// <summary>Renames the unreadable list to a name not in use yet; when that fails the exception goes up and nothing is saved over it.</summary>
    private void SetAside()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
        var stem = Path.GetFileNameWithoutExtension(file) + ".ilegivel";
        var aside = Path.Combine(dir, stem + ".json");
        for (int n = 2; File.Exists(aside); n++) aside = Path.Combine(dir, $"{stem} ({n}).json");
        File.Move(file, aside);
    }

    private void Write(IReadOnlyList<BackupEntry> list)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file));
        if (dir is not null) Directory.CreateDirectory(dir);
        var tmp = file + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(list, Json)));
            fs.Flush(true);
        }
        File.Move(tmp, file, overwrite: true);
    }
}
