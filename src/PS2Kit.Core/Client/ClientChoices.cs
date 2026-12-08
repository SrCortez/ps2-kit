using PS2Kit.Core.Art;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Client;

/// <summary>What the user chose to do with the stick.</summary>
public enum ClientMode { AddOnly, KeepSome }

/// <summary>Art the technician picked by hand for one game: options from the catalog and/or local image files.</summary>
public sealed record ManualArt(IReadOnlyDictionary<ArtType, ArtOption> Chosen, IReadOnlyDictionary<ArtType, string> LocalImages);

/// <summary>Everything the wizard collected. Keys are <see cref="StickExam.KeyOf"/> keys unless said otherwise.</summary>
public sealed record ClientChoices(ClientMode Mode, StickReading Reading)
{
    /// <summary>Games that stay (only used in "Manter alguns").</summary>
    public IReadOnlySet<string> Kept { get; init; } = new HashSet<string>();

    /// <summary>Game key to the title the technician accepted. Entering games use the library path as key.</summary>
    public IReadOnlyDictionary<string, string> Titles { get; init; } = new Dictionary<string, string>();

    public bool FillArt { get; init; }

    /// <summary>Game key to the art picked by hand.</summary>
    public IReadOnlyDictionary<string, ManualArt> ManualArt { get; init; } = new Dictionary<string, ManualArt>();

    /// <summary>Game code to the key of the copy that stays. No entry: both copies stay.</summary>
    public IReadOnlyDictionary<string, string> DuplicateKeep { get; init; } = new Dictionary<string, string>();

    /// <summary>Names of the OPL folders that stay; null means all of them.</summary>
    public IReadOnlySet<string>? KeptFolders { get; init; }

    /// <summary>Relative paths of stray entries that stay (in "Manter alguns").</summary>
    public IReadOnlySet<string> KeptStrays { get; init; } = new HashSet<string>();

    /// <summary>Relative paths of stray entries to delete (in "Somente adicionar").</summary>
    public IReadOnlySet<string> DeletedStrays { get; init; } = new HashSet<string>();

    public IReadOnlyList<LibraryGame> NewGames { get; init; } = [];

    /// <summary>PS1 games chosen from the library (they go to POPS and APPS).</summary>
    public IReadOnlyList<Ps1Game> NewPs1Games { get; init; } = [];

    /// <summary>Null: the default profile of the stick.</summary>
    public ProfileId? Profile { get; init; }

    /// <summary>Title database for entering games whose file name is only the code. Null: none.</summary>
    public ITitleLookup? TitleDb { get; init; }

    /// <summary>
    /// Keys of the name fixes accepted in step 2. Only these games change name on their own; a declined fix keeps
    /// the exact name the game has today.
    /// </summary>
    public IReadOnlySet<string> AcceptedRenames { get; init; } = new HashSet<string>();
}
