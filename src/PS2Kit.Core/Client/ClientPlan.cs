using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Client;

/// <param name="Key">The <see cref="StickExam.KeyOf"/> key of the game.</param>
/// <param name="Target">Where the game will live after the job (an ISO over 4 GB on FAT32 becomes ul).</param>
/// <param name="FinalName">File name (ISO) or ul.cfg name (ul) the game ends up with.</param>
public sealed record PlannedGame(string Key, InstalledGame Game, string Title, GameStorage Target, string FinalName, bool Renamed);

/// <summary>The name a game from the library gets on the stick.</summary>
/// <param name="Title">The title used (edited by hand, or from the file name, the database or the code).</param>
/// <param name="FinalName">File name (ISO) or ul.cfg name (ul) the game is written with.</param>
/// <param name="SuggestedTitle">A different title to offer when the final name is taken by a game of another code; null otherwise.</param>
public sealed record EnteringName(LibraryGame Game, string Title, string FinalName, string? SuggestedTitle);

public sealed record SpaceSummary(long CapacityBytes, long StayingBytes, long LeavingBytes, long EnteringBytes, long RemainingBytes)
{
    public bool Fits => RemainingBytes >= 0;
}

/// <summary>The whole job as the wizard shows it for review and the runner executes it.</summary>
public sealed record ClientPlan(
    ClientMode Mode,
    StickFacts Stick,
    ProfileId? Profile,
    IReadOnlyList<PlannedGame> Staying,
    IReadOnlyList<InstalledGame> Leaving,
    IReadOnlyList<LibraryGame> Entering,
    IReadOnlyList<OplFolder> KeptFolders,
    IReadOnlyList<StrayEntry> KeptStrays,
    IReadOnlyList<StrayEntry> DeletedStrays,
    IReadOnlyList<string> ArtToFill,
    IReadOnlyDictionary<string, ManualArt> ManualArt,
    SpaceSummary Space,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Warnings)
{
    /// <summary>"Manter alguns" formats the stick; "Somente adicionar" never does.</summary>
    public bool Formats => Mode == ClientMode.KeepSome;

    /// <summary>Name format of the games on the stick after the job (exFAT: Nome.iso; the others: CÓDIGO.Nome.iso).</summary>
    public IsoNaming Naming { get; init; } = IsoNaming.Old;

    /// <summary>Library path to the title of each entering game (saved with the job, so a resume writes the same names).</summary>
    public IReadOnlyDictionary<string, string> EnteringTitles { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The name of each entering game, in the order of <see cref="Entering"/>.</summary>
    public IReadOnlyList<EnteringName> EnteringNames { get; init; } = [];

    /// <summary>PS1 games that will be written: the chosen ones without a problem and not already on the stick.</summary>
    public IReadOnlyList<Ps1Game> EnteringPs1 { get; init; } = [];

    /// <summary>True when the stick is exFAT after the job (the PS1 launcher then needs the exFAT drivers).</summary>
    public bool Ps1ExFat { get; init; }

    /// <summary>Art bytes of the staying games (they go to the backup too).</summary>
    public long StayingArtBytes { get; init; }

    public int Renames => Staying.Count(g => g.Renamed);

    /// <summary>Bytes that go to the backup before formatting (real sizes, not rounded).</summary>
    public long BackupBytes => Formats
        ? Staying.Sum(g => g.Game.SizeBytes) + StayingArtBytes + KeptFolders.Sum(f => f.SizeBytes) + KeptStrays.Sum(s => s.SizeBytes)
        : 0;

    /// <summary>
    /// The largest single file that goes to the backup (an ISO game or a loose file; ul parts are under 4 GB). The
    /// size of the biggest file inside a kept folder is not known here, so folders count as small.
    /// </summary>
    public long LargestBackupFileBytes => Formats
        ? Staying.Where(g => g.Game.Storage != GameStorage.Ul).Select(g => g.Game.SizeBytes)
            .Concat(KeptStrays.Where(s => !s.IsFolder).Select(s => s.SizeBytes)).DefaultIfEmpty(0).Max()
        : 0;
}
