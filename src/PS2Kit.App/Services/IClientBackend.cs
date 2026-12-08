using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Services;

/// <summary>The disk of the stick being updated, ready to format, or the pt-BR reason why it cannot be formatted.</summary>
public sealed record StickDisk(DiskChoice? Disk, string? WhyNot);

/// <summary>
/// Everything the "Atualizar pendrive" screen asks of the outside world (faked in tests by <c>FakeClientBackend</c>).
/// Readings and lists run off the UI thread.
/// </summary>
public interface IClientBackend
{
    AppSettings LoadSettings();
    void SaveSettings(AppSettings s);

    /// <summary>Reads the stick (step 1). Throws an <see cref="IOException"/> in pt-BR when it cannot be read.</summary>
    Task<StickReading> ReadAsync(string root, CancellationToken ct);

    /// <summary>The title base (loaded once, then reused). Throws when it cannot be loaded (no network).</summary>
    Task<ITitleLookup> TitlesAsync(CancellationToken ct);

    /// <summary>The library folder's games. Throws a pt-BR <see cref="IOException"/> (or subclass) when the folder is missing.</summary>
    Task<IReadOnlyList<LibraryGame>> LoadLibraryAsync(string folder, IProgress<(int Done, int Total)> p, CancellationToken ct);

    /// <summary>
    /// What organizing the library's file names would change: reads the library (through the index), asks for the titles
    /// (the plan goes on without them when they cannot be loaded) and touches no file. Throws a pt-BR <see cref="IOException"/>
    /// when the folder cannot be read.
    /// </summary>
    Task<LibraryNamePlan> PlanLibraryNamesAsync(string folder, CancellationToken ct);

    /// <summary>Renames the chosen files (off the UI thread) and points the library index at the new names.</summary>
    Task<LibraryRenameReport> RenameLibraryAsync(string folder, IReadOnlyList<LibraryRename> chosen, CancellationToken ct);

    /// <summary>How many files the last organization of this folder can still put back.</summary>
    int LibraryUndoCount(string folder);

    /// <summary>True when a "Desfazer" of another folder (or one that cannot be read) is kept and organizing this folder would replace it.</summary>
    bool LibraryHasOtherUndo(string folder);

    /// <summary>Puts the names back as they were before the last organization and points the library index at them.</summary>
    Task<LibraryRenameReport> UndoLibraryRenamesAsync(string folder, CancellationToken ct);

    /// <summary>How many .zso files the library folder holds (0 when it cannot be read). Reads the folder, not the index.</summary>
    int LibraryZsoCount(string folder);

    /// <summary>Free bytes of the drive that holds <paramref name="folder"/>; -1 when Windows cannot tell.</summary>
    long LibraryFreeBytes(string folder);

    /// <summary>One row per .zso of the library (off the UI thread). Throws a pt-BR <see cref="IOException"/> when the folder is missing.</summary>
    Task<IReadOnlyList<LibraryZso>> PlanLibraryZsosAsync(string folder, CancellationToken ct);

    /// <summary>Creates and checks the ISOs of the chosen .zso files, one game at a time. Never throws when cancelled: the report says so.</summary>
    Task<ZsoConvertReport> ConvertLibraryZsosAsync(string folder, IReadOnlyList<LibraryZso> chosen, IProgress<ZsoConvertProgress> p, CancellationToken ct);

    /// <summary>Sends to the Recycle Bin the .zso files of the games just converted; the lines of what failed.</summary>
    IReadOnlyList<string> RecycleLibraryZsos(string folder, IReadOnlyList<ZsoConversion> done);

    /// <summary>How many ISOs "Desfazer a última conversão" would send to the Recycle Bin.</summary>
    int LibraryZsoUndoCount(string folder);

    /// <summary>True when a "Desfazer" of a conversion in another folder (or one that cannot be read) is kept and converting here would replace it.</summary>
    bool LibraryZsoHasOtherUndo(string folder);

    /// <summary>Sends to the Recycle Bin the ISOs of the last conversion that are still as they were written.</summary>
    Task<ZsoUndoReport> UndoLibraryZsosAsync(string folder, CancellationToken ct);

    /// <summary>The <c>.iso.part</c> files an interrupted conversion left (only the recorded ones).</summary>
    IReadOnlyList<string> LibraryZsoLeftovers(string folder);

    /// <summary>Deletes the recorded leftovers; how many were deleted.</summary>
    int DeleteLibraryZsoLeftovers(string folder);

    /// <summary>The PS1 folder's games. Throws a pt-BR <see cref="IOException"/> (or subclass) when the folder is missing.</summary>
    Task<IReadOnlyList<Ps1Game>> LoadPs1LibraryAsync(string folder, IProgress<(int Done, int Total)> p, CancellationToken ct);

    /// <summary>The drives that could hold the backup, each with the reason it cannot (or null when it can).</summary>
    /// <param name="largestFileBytes">The largest single file that goes to the backup (a FAT32 drive cannot hold one over 4 GB).</param>
    Task<IReadOnlyList<BackupDrive>> ListBackupDrivesAsync(string stickRoot, long neededBytes, long largestFileBytes);

    /// <summary>The disk of the stick, only when the Formatar screen would offer it.</summary>
    Task<StickDisk> FindStickDiskAsync(string stickRoot);

    /// <summary>The format step that goes through the Formatar screen's own <c>IFormatClient</c>, unchanged.</summary>
    IFormatStep FormatStep(DiskChoice disk, ProfileId profile);

    JobState? PendingJob();

    /// <summary>A job file that could not be read and was set aside, with the backups a job was still using; null without one.</summary>
    UnreadableJob? UnreadableJob();
    Task<JobOutcome> StartAsync(ClientPlan plan, string? backupRoot, IFormatStep? format, IProgress<JobProgress> p, CancellationToken ct);
    Task<JobOutcome> ResumeAsync(string stickRoot, IFormatStep? format, IProgress<JobProgress> p, CancellationToken ct);
    void Discard();

    /// <summary>Backups the cleanup may offer now (never the active job's), with games and size from their records.</summary>
    IReadOnlyList<BackupEntry> BackupsForCleanup();
    BackupCleanupResult DeleteBackups(IReadOnlyList<BackupEntry> chosen);
}
