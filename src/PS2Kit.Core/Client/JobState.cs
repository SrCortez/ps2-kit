using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PS2Kit.Core.Client;

/// <summary>Where the stick-update job is. Saved before each stage starts, so a resume knows what is safe to do.</summary>
public enum JobStage { Start, Deleting, Renaming, BackingUp, BackupVerified, Formatting, Formatted, Restoring, AddingNew, AddingPs1, Art, Checking, Done }

/// <summary>The job as saved in <c>dados\trabalho-pendrive.json</c>.</summary>
/// <param name="StickRoot">Root of the stick being updated now (it changes after formatting or when the letter changes).</param>
public sealed record JobState(string Id, ClientPlan Plan, JobStage Stage, string StickRoot, DateTime StartedUtc)
{
    public string? BackupFolder { get; init; }

    /// <summary>Id of the backup's manifest and of its entry in the backup list.</summary>
    public string? BackupId { get; init; }

    public uint? SerialBefore { get; init; }
    public uint? SerialAfter { get; init; }

    /// <summary>Items already copied to the backup (and, after the check, known to match).</summary>
    public IReadOnlyList<BackupItem> BackedUp { get; init; } = [];

    /// <summary>Keys of the items already finished in the stages after formatting.</summary>
    public IReadOnlySet<string> Done { get; init; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>
/// A job file that could not be read or trusted, kept beside the job's own file, and the backups that a job was still
/// using according to the list of backups (they may hold the only copy of the games that were on the stick).
/// </summary>
public sealed record UnreadableJob(string File, IReadOnlyList<string> BackupFolders);

/// <summary>Keeps the half-done job in one file. Writes are atomic (temporary file, then rename).</summary>
public sealed class JobStore(string file)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(), new ReadOnlyStringSetConverter() },
    };

    /// <summary>System.Text.Json cannot create an <see cref="IReadOnlySet{T}"/> by itself: read it as a <see cref="HashSet{T}"/>.</summary>
    private sealed class ReadOnlyStringSetConverter : JsonConverter<IReadOnlySet<string>>
    {
        public override IReadOnlySet<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<HashSet<string>>(ref reader, options) is { } set ? new HashSet<string>(set, StringComparer.Ordinal) : null;

        public override void Write(Utf8JsonWriter writer, IReadOnlySet<string> value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.Order(StringComparer.Ordinal).ToList(), options);
    }

    private string? _stuck;

    /// <summary>
    /// The saved job, or null when there is none. A file that cannot be read, or whose content cannot be trusted
    /// (see <see cref="IsSound"/>), is renamed to <c>trabalho-pendrive.ilegivel.json</c> (kept for inspection, never
    /// written over) and null is returned; <see cref="UnreadableFile"/> then names it.
    /// </summary>
    public JobState? Load()
    {
        if (!File.Exists(file)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<JobState>(File.ReadAllText(file, Encoding.UTF8), Json);
            if (s is null || s.Plan is null || string.IsNullOrEmpty(s.Id) || string.IsNullOrEmpty(s.StickRoot))
                throw new JsonException("Trabalho incompleto.");
            s = s with
            {
                BackedUp = s.BackedUp ?? [],
                Done = new HashSet<string>(s.Done ?? new HashSet<string>(), StringComparer.Ordinal),
            };
            if (!IsSound(s)) throw new JsonException("Trabalho com dados inválidos.");
            return s;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            SetAside();
            return null;
        }
    }

    /// <summary>
    /// The job file that was set aside because it could not be read (the newest one), or null when there is none.
    /// It stays there until someone deletes it by hand, so the warning about it survives closing the program.
    /// </summary>
    public string? UnreadableFile()
    {
        if (_stuck is not null && File.Exists(_stuck)) return _stuck;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
            if (!Directory.Exists(dir)) return null;
            return Directory.EnumerateFiles(dir, AsideStem + "*.json")
                .OrderByDescending(AsideNumber).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the runner takes for granted in a job it did not just write: no null lists, a backup folder that is a
    /// direct child of a <c>PS2 Kit - backups</c> folder (it is written to and cleaned on a resume), and backed-up
    /// files named by a path that stays inside that folder (they are read from it and copied to the stick).
    /// </summary>
    private static bool IsSound(JobState s)
    {
        var p = s.Plan;
        if (p.Stick is null || p.Space is null || p.Staying is null || p.Leaving is null || p.Entering is null
            || p.KeptFolders is null || p.KeptStrays is null || p.DeletedStrays is null || p.ArtToFill is null
            || p.ManualArt is null || p.Problems is null || p.Warnings is null
            || p.EnteringTitles is null || p.EnteringNames is null || p.EnteringPs1 is null) return false;
        if (p.Staying.Any(g => g is null || g.Key is null || g.Game is null || g.Game.Path is null || g.Title is null || g.FinalName is null)
            || p.Leaving.Any(g => g is null || g.Path is null)
            || p.Entering.Any(g => g is null || g.Path is null)
            || p.KeptFolders.Any(f => f is null || f.Name is null)
            || p.KeptStrays.Any(x => x is null || x.RelativePath is null)
            || p.DeletedStrays.Any(x => x is null || x.RelativePath is null)
            || p.ArtToFill.Any(a => a is null)
            || p.ManualArt.Values.Any(a => a is null)
            || p.EnteringNames.Any(n => n is null)
            || p.EnteringPs1.Any(g => g is null || g.Discs is null)) return false;
        if (s.BackedUp.Any(i => i is null || i.Key is null || i.Files is null
            || i.Files.Any(f => f is null || f.Sha256 is null || !StaysInside(f.RelativePath)))) return false;
        return s.BackupFolder is null ? !p.Formats : IsBackupFolder(s.BackupFolder);
    }

    /// <summary>A relative path with no drive, no root and no <c>..</c>: joined to a folder it never leaves it.</summary>
    private static bool StaysInside(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':')) return false;
        return !relative.Split('\\', '/').Any(part => part == "..");
    }

    private static bool IsBackupFolder(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return false;
        string full;
        try { full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return false; }
        return Path.GetFileName(full).Length > 0
            && string.Equals(Path.GetFileName(Path.GetDirectoryName(full)), BackupWriter.ParentFolder, StringComparison.OrdinalIgnoreCase);
    }

    public void Save(JobState s)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file));
        if (dir is not null) Directory.CreateDirectory(dir);
        var tmp = file + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(s, Json)));
            fs.Flush(true);
        }
        File.Move(tmp, file, overwrite: true);
    }

    public void Delete()
    {
        if (File.Exists(file)) File.Delete(file);
    }

    private string AsideStem => Path.GetFileNameWithoutExtension(file) + ".ilegivel";

    /// <summary>1 for <c>….ilegivel.json</c>, n for <c>….ilegivel (n).json</c>: the highest is the newest.</summary>
    private static int AsideNumber(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        int open = name.LastIndexOf('(');
        return open > 0 && name.EndsWith(')') && int.TryParse(name[(open + 1)..^1], out var n) ? n : 1;
    }

    private void SetAside()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file)) ?? "";
        var aside = Path.Combine(dir, AsideStem + ".json");
        for (int n = 2; File.Exists(aside); n++) aside = Path.Combine(dir, $"{AsideStem} ({n}).json");   // an older one is never written over
        try
        {
            File.Move(file, aside);
            _stuck = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _stuck = file;   // stays where it is; Load keeps answering null and the warning names this file
        }
    }
}
