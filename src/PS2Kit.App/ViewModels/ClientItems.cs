using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.ViewModels;

/// <summary>A name the exam proposes to fix. The title can be edited; <see cref="FinalName"/> follows it.</summary>
public sealed partial class FixRow : ObservableObject
{
    private string _editableTitle;

    private readonly IsoNaming _naming;

    public FixRow(NameFix fix, IsoNaming naming)
    {
        Fix = fix;
        _naming = naming;
        _editableTitle = fix.ProposedTitle;
    }

    public NameFix Fix { get; }
    public string Key => Fix.Key;
    public string CurrentName => Fix.CurrentName;
    public string Reason => Fix.Reason;

    [ObservableProperty] public partial bool Accept { get; set; }

    public string EditableTitle
    {
        get => _editableTitle;
        set
        {
            if (!SetProperty(ref _editableTitle, value ?? "")) return;
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(FinalName));
        }
    }

    /// <summary>The title that is used: the edited one, or the proposed one when the box was emptied.</summary>
    public string Title => string.IsNullOrWhiteSpace(_editableTitle) ? Fix.ProposedTitle : _editableTitle.Trim();

    /// <summary>The name the game gets if accepted, as the planner will write it.</summary>
    public string FinalName => StickExam.FinalName(Fix.Game, Title, _naming);
}

/// <summary>A game with missing art. Double click opens the art picker; what is saved there is only remembered.</summary>
public sealed partial class ArtRow : ObservableObject
{
    public ArtRow(ArtGap gap) => Gap = gap;

    public ArtGap Gap { get; }
    public string Key => Gap.Key;
    public string Title => Gap.Game.Title;
    public string MissingText => string.Format(Format.Culture, Strings.Client_ArtMissing, ArtLabels.Join(Gap.Missing));

    /// <summary>What the technician picked by hand (nothing is written before the job runs).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(PickedText))]
    public partial ArtSelection? Selection { get; set; }

    public bool HasSelection => Selection is not null;
    public string? PickedText => Selection is null ? null : string.Format(Format.Culture, Strings.Client_ArtPicked, ArtLabels.Join(Selection.Slots));
}

public sealed record DuplicateCopy(string Key, string Text);

/// <summary>One game that is on the stick twice. No choice means both stay.</summary>
public sealed class DuplicateRow : ObservableObject
{
    private string? _chosenKey;

    public DuplicateRow(DuplicateGroup group)
    {
        Group = group;
        Copies = group.Copies.Select(c => new DuplicateCopy(StickExam.KeyOf(c),
            string.Format(Format.Culture, Strings.Client_CopyLine,
                c.Storage == GameStorage.Ul ? c.Title : Path.GetFileName(c.Path), Format.Size(c.SizeBytes)))).ToList();
    }

    public DuplicateGroup Group { get; }
    public string Code => Group.Code.Value;
    public bool CanChoose => Group.CanChoose;
    public IReadOnlyList<DuplicateCopy> Copies { get; }

    /// <summary>What the box offers: "Ficar com os dois" (empty key) and then each copy.</summary>
    public IReadOnlyList<DuplicateCopy> Choices => [new DuplicateCopy("", Strings.Client_DuplicateBoth), .. Copies];

    /// <summary>The box's value: the key of the copy that stays, or empty for both.</summary>
    public string ChoiceKey
    {
        get => ChosenKey ?? "";
        set => ChosenKey = value.Length == 0 ? null : value;
    }

    public string? Note => CanChoose ? null : Strings.Client_DuplicateUlNote;

    /// <summary>The key of the copy that stays; null means both. Ignored when the choice is not allowed or not one of the copies.</summary>
    public string? ChosenKey
    {
        get => _chosenKey;
        set
        {
            if (value is not null && (!CanChoose || !Copies.Any(c => c.Key == value))) return;
            if (SetProperty(ref _chosenKey, value)) OnPropertyChanged(nameof(ChoiceKey));
        }
    }
}

/// <summary>A file or folder that is not a game nor the OPL's. Step 2 may delete it; step 3 ("Manter alguns") may keep it.</summary>
public sealed partial class StrayRow : ObservableObject
{
    public StrayRow(StrayEntry entry)
    {
        Entry = entry;
        Keep = entry.KeepByDefault || entry.MaybeGame;
    }

    public StrayEntry Entry { get; }
    public string RelativePath => Entry.RelativePath;
    public string Why => Entry.Why;
    public bool IsFolder => Entry.IsFolder;
    public string SizeText => Format.Size(Entry.SizeBytes);

    /// <summary>"Somente adicionar": delete it (only when marked).</summary>
    [ObservableProperty] public partial bool Delete { get; set; }

    /// <summary>"Manter alguns": bring it back after the format (unmarked by default, except a part that may belong to a whole game).</summary>
    [ObservableProperty] public partial bool Keep { get; set; }
}

/// <summary>A game of the stick in the "Manter alguns" list.</summary>
public sealed partial class KeepRow : ObservableObject
{
    public KeepRow(string key, InstalledGame game, bool isChecked)
    {
        Key = key;
        Game = game;
        Checked = isChecked;
    }

    public string Key { get; }
    public InstalledGame Game { get; }
    public string Name => Game.Code is null ? Path.GetFileName(Game.Path) : Game.Title;
    public long SizeBytes => Game.SizeBytes;
    public string SizeText => Format.Size(SizeBytes);

    /// <summary>Why a game without a code starts unmarked in "Manter alguns"; null for a game with a code.</summary>
    public string? NoCodeReason => Game.Code is null ? Strings.Client_KeepNoCode : null;

    [ObservableProperty] public partial bool Checked { get; set; }
}

/// <summary>
/// A game of the library in step 3, of PS2 (<see cref="Game"/>) or of PS1 (<see cref="Ps1"/>). One row per game, kept
/// between searches, so the mark survives a new search.
/// </summary>
public sealed partial class LibraryRow : ObservableObject
{
    public LibraryRow(LibraryGame game) => Game = game;

    public LibraryRow(Ps1Game ps1) => Ps1 = ps1;

    /// <summary>The PS2 game; null for a PS1 row.</summary>
    public LibraryGame? Game { get; }

    /// <summary>The PS1 game; null for a PS2 row.</summary>
    public Ps1Game? Ps1 { get; }

    public bool IsPs1 => Ps1 is not null;

    /// <summary>Unique among both lists: the path of a PS2 game, "ps1:" and the key of a PS1 game.</summary>
    public string Key => Game?.Path ?? "ps1:" + Ps1!.Key;

    public string Name => Game?.Name ?? Ps1!.Name;
    public long SizeBytes => Game?.SizeBytes ?? Ps1!.SizeBytes;
    public string SizeText => Problem is not null && SizeBytes == 0 ? "" : Format.Size(SizeBytes);

    /// <summary>The tag of the platform column: "PS1" or "PS2".</summary>
    public string PlatformText => IsPs1 ? Strings.Client_PlatformPs1 : Strings.Client_PlatformPs2;

    /// <summary>"1 disco" or "3 discos" for a PS1 game; empty for PS2 (and for a PS1 file that is not a disc).</summary>
    public string DiscsText => Ps1?.Discs.Count switch
    {
        null or 0 => "",
        1 => Strings.Client_DiscsOne,
        var n => string.Format(Format.Culture, Strings.Client_DiscsMany, n),
    };

    /// <summary>Why a PS1 file cannot go (says what to do); the row cannot be marked. Null when it can.</summary>
    public string? Problem => Ps1?.Problem;

    /// <summary>
    /// Remarks on a PS1 game, one per line: a .cue whose .bin names were corrected, and a game whose code was not found,
    /// which goes without cover (a .zip is read only during the job).
    /// </summary>
    public string? Note
    {
        get
        {
            if (Ps1 is not { Problem: null } g) return null;
            var noCode = g.Code is null && g.Discs.Count > 0 && g.Discs[0].Kind != Ps1SourceKind.Zip ? Strings.Client_Ps1NoCode : null;
            return (g.Note, noCode) switch
            {
                (null, null) => null,
                ({ } a, { } b) => a + "\n" + b,
                _ => g.Note ?? noCode,
            };
        }
    }

    [ObservableProperty] public partial bool IsChosen { get; set; }

    /// <summary>What "Conferir as cópias" found for this PS2 game; null when it was not checked (or is a CD, which is not compared).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CopyText), nameof(CopyIsDifferent))]
    public partial PS2Kit.Core.Redump.RedumpVerdict? CopyVerdict { get; set; }

    public string? CopyText => CopyVerdict switch
    {
        PS2Kit.Core.Redump.RedumpVerdict.Known => Strings.Client_CopyKnown,
        PS2Kit.Core.Redump.RedumpVerdict.Different => Strings.Client_CopyDifferent,
        _ => null,
    };

    public bool CopyIsDifferent => CopyVerdict == PS2Kit.Core.Redump.RedumpVerdict.Different;

    /// <summary>The game already stays on the stick: the row cannot be marked (and is unmarked when this turns on).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    public partial bool AlreadyOnStick { get; set; }

    /// <summary>False while the game stays on the stick, or when a PS1 file has a problem.</summary>
    public bool CanChoose => !AlreadyOnStick && Problem is null;

    partial void OnIsChosenChanged(bool value)
    {
        if (value && !CanChoose) IsChosen = false;
    }

    partial void OnAlreadyOnStickChanged(bool value)
    {
        if (value && IsChosen) IsChosen = false;
    }
}

/// <summary>An OPL folder (VMC, CFG, ...) in the "Manter alguns" list.</summary>
public sealed partial class FolderRow : ObservableObject
{
    public FolderRow(OplFolder folder, bool isChecked)
    {
        Folder = folder;
        Checked = isChecked;
    }

    public OplFolder Folder { get; }
    public string Name => Folder.Name;
    public string SizeText => Format.Size(Folder.SizeBytes);

    [ObservableProperty] public partial bool Checked { get; set; }
}

/// <summary>One of the four steps of the header; "1 Ler o pendrive".</summary>
public sealed record StepItem(int Number, string Title, bool IsCurrent, string? Note = null)
{
    public string Label => Note is null ? $"{Number} {Title}" : $"{Number} {Title}, {Note}";

    /// <summary>For screen readers: says which step is the current one.</summary>
    public string? Status => IsCurrent ? Strings.Client_StepCurrent : null;

    /// <summary>What the screen reader says for the item (without it, the record's own text with every field).</summary>
    public override string ToString() => Status is null ? Label : $"{Label}, {Status}";
}
