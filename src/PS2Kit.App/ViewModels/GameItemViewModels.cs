using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.ViewModels;

/// <summary>A game already on the drive (one row of "No pendrive").</summary>
public sealed class InstalledGameViewModel(InstalledGame model)
{
    public InstalledGame Model { get; } = model;
    public string Title => Model.Title;
    public string Code => Model.Code?.Value ?? "—";

    public bool IsPs1 => Model.Storage == GameStorage.Ps1;

    public string StorageText => Model.Storage switch
    {
        GameStorage.IsoCd => "CD",
        GameStorage.Ul => "ul",
        GameStorage.Ps1 => "PS1",
        _ => "DVD",
    };

    /// <summary>Prefix of the game's art files: the launcher ELF name for PS1, the code for PS2 (null without one).</summary>
    public string? ArtKey => IsPs1 ? Ps1OnStick.ArtKey(Model) : Model.Code?.Value;

    public string SizeText => Format.Size(Model.SizeBytes);

    private IReadOnlyList<ArtType>? _artPresent;

    private IReadOnlyList<ArtType> ArtPresent => _artPresent ??=
        Model.ArtTypesPresent.Select(t => Enum.TryParse<ArtType>(t, ignoreCase: true, out var a) ? (ArtType?)a : null)
            .OfType<ArtType>().Distinct().ToList();

    public string ArtText => ArtPresent.Count == 0
        ? Strings.Games_ArtNone
        : string.Format(Format.Culture, Strings.Art_Position, ArtPresent.Count, ArtLabels.Order.Length);

    public bool HasCover => ArtPresent.Contains(ArtType.COV);

    /// <summary>The disc image OPL shows (the ICO art).</summary>
    public bool HasDisc => ArtPresent.Contains(ArtType.ICO);

    public string CoverText => HasCover ? Strings.Games_Yes : Strings.Games_No;

    /// <summary>PS1 games have no disc image in OPL.</summary>
    public string DiscText => IsPs1 ? "—" : HasDisc ? Strings.Games_Yes : Strings.Games_No;

    /// <summary>The game has a settings file (<c>CFG/&lt;code&gt;.cfg</c>) on the stick; PS1 games have none.</summary>
    // A PS1 game too: its CHEATS.TXT (the modes of "Configurar…").
    public string ConfigText => Model.HasConfig ? Strings.Games_Yes : Strings.Games_No;

    /// <summary>The game has a cheat file (<c>CHT/&lt;code&gt;.cht</c>) on the stick; PS1 games have none.</summary>
    public string CheatsText => IsPs1 ? "—" : Model.HasCheats ? Strings.Games_Yes : Strings.Games_No;

    public string ArtTooltip => ArtPresent.Count == 0
        ? Strings.Games_ArtNoneTooltip
        : ArtLabels.Join(ArtPresent);

    /// <summary>What a screen reader announces for the row (WPF uses ToString for it).</summary>
    public override string ToString() => $"{Title}, {Code}, {StorageText}, {SizeText}";
}

/// <summary>An ISO waiting to be added (one editable row of "Para adicionar").</summary>
public sealed partial class PendingGameViewModel : ObservableObject
{
    public static readonly DiscMedia[] MediaChoices = [DiscMedia.CD, DiscMedia.DVD];

    private readonly Action<PendingGameViewModel> _changed;

    public PendingGameViewModel(PendingGame model, Action<PendingGameViewModel> changed)
    {
        Model = model;
        _changed = changed;
        Problem = model.Problem;
        Mode = model.Mode;
    }

    /// <summary>The record sent to the Core, kept in sync with the edits.</summary>
    public PendingGame Model { get; private set; }

    public string FileName => Path.GetFileName(Model.IsoPath);
    public string Code => Model.Disc?.Code.Value ?? "—";
    public string SizeText => Model.Disc is { } d ? Format.Size(d.SizeBytes) : "";
    public bool CanEdit => Model.Disc is not null && !IsDone && !IsWorking;

    /// <summary>What a screen reader announces for the row (WPF uses ToString for it).</summary>
    public override string ToString() => $"{Title}, {Code}";

    public string Title
    {
        get => Model.Title;
        set
        {
            if (value == Model.Title) return;
            Model = Model with { Title = value ?? "" };
            OnPropertyChanged();
            _changed(this);
        }
    }

    public DiscMedia Media
    {
        get => Model.Media;
        set
        {
            if (value == Model.Media) return;
            Model = Model with { Media = value };
            OnPropertyChanged();
            _changed(this);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd))]
    public partial string? Problem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    public partial CopyMode Mode { get; private set; }

    public string ModeText => Mode switch
    {
        CopyMode.Ul => Strings.Games_ModeUl,
        CopyMode.Zso => Strings.Games_ModeZso,
        _ => Strings.Games_ModeWhole,
    };

    /// <summary>Non-blocking warning from the Core (for example, the boot file is not in the ISO).</summary>
    public string? Warning => Model.Warning;

    /// <summary>Said under a game that comes from a package; null for every other source and for a row with a problem.</summary>
    public string? SourceNote => Model.Disc?.Source == SourceKind.Package ? Strings.Games_PackageNote : null;

    public string? DuplicateWarning => Model.DuplicateOf is { } c
        ? string.Format(Format.Culture, Strings.Games_DuplicateCode, c.Value)
        : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd), nameof(CanEdit))]
    public partial bool IsDone { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsWorking { get; set; }

    [ObservableProperty] public partial string? Result { get; set; }

    /// <summary>The four parts of the failure the row's <see cref="Result"/> tells about; set after the text, cleared when the text changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResultError))]
    public partial PS2Kit.App.Errors.ErrorInfo? ResultError { get; set; }

    public bool HasResultError => ResultError is not null;

    partial void OnResultChanged(string? value) => ResultError = null;
    [ObservableProperty] public partial bool ResultIsError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArtText))]
    public partial ArtSelection? ManualArt { get; set; }

    public string ArtText => ManualArt is null ? Strings.Games_ArtAuto : Strings.Games_ArtManual;

    public bool CanAdd => Model.Disc is not null && Problem is null && !IsDone;

    internal void MarkDuplicate(GameCode code)
    {
        Model = Model with { DuplicateOf = code };
        OnPropertyChanged(nameof(DuplicateWarning));
    }

    /// <summary>Recomputes mode and problem from the current title, CD/DVD and the "OPL antigo" / "ZSO" switches (same rules as the copy).</summary>
    /// <param name="library">True on the network library: the reason speaks of it, not of a pendrive.</param>
    internal void Revalidate(DriveTarget target, bool oldOpl, bool zso = false, bool library = false)
    {
        if (IsDone) return;
        Model = Model with { OldOpl = oldOpl, Zso = zso };
        if (Model.Disc is null) return; // unreadable ISO: keeps the Core's explanation
        var title = GameFileName.SanitizeTitle(Model.Title ?? "");
        var disc = Model.Disc with { Media = Model.Media };
        Mode = CopyPlanner.Choose(target, disc, oldOpl, zso);
        Model = Model with { Mode = Mode };
        Problem = title.Length == 0 ? Strings.Games_NeedTitle : CopyPlanner.WhyCannotCopy(target, disc, Mode, title);
        if (library) Problem = Services.LibraryWords.Fix(Problem);
    }
}
