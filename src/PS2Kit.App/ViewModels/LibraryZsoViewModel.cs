using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Library;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The choice window of "Converter ZSO para ISO": one row per .zso of the library, each with a box that starts checked
/// (unchecked and locked when it cannot be converted), the space the checked ones need against the free space of the library
/// drive, and a warning when a previous "Desfazer" would be replaced. Choosing converts nothing: the caller converts
/// the <see cref="Chosen"/> rows.
/// </summary>
public sealed partial class LibraryZsoViewModel : ObservableObject
{
    private readonly long _freeBytes;

    /// <param name="freeBytes">Free bytes of the library drive; negative when unknown (the Core checks again before each game).</param>
    /// <param name="replacesOtherUndo">True when the "Desfazer" that would be replaced is of another folder (or cannot be read).</param>
    public LibraryZsoViewModel(IReadOnlyList<LibraryZso> items, long freeBytes, bool replacesUndo, bool replacesOtherUndo = false)
    {
        _freeBytes = freeBytes;
        Rows = items.Select(z => new LibraryZsoRow(z)).ToList();
        foreach (var row in Rows) row.PropertyChanged += OnRowChanged;
        Warning = replacesUndo ? Strings.Zso_Warning : replacesOtherUndo ? Strings.Zso_WarningOther : null;
    }

    public IReadOnlyList<LibraryZsoRow> Rows { get; }

    /// <summary>Said above the list when converting again replaces the previous "Desfazer"; null when it does not.</summary>
    public string? Warning { get; }

    /// <summary>"Os arquivos .zso continuam no acervo."</summary>
    public string KeepText => Strings.Zso_Keep;

    // The converter wants each ISO plus a margin free before each game; the sum keeps one margin per game.
    private long NeededBytes => Rows.Where(r => r.Checked).Sum(r => r.Zso.IsoBytes + CopyPlanner.SpareBytes);

    /// <summary>"Precisa de X livres no disco do acervo (tem Y)." for the checked rows.</summary>
    public string SpaceText => _freeBytes < 0
        ? string.Format(Format.Culture, Strings.Zso_SpaceUnknown, Format.Size(NeededBytes))
        : string.Format(Format.Culture, Strings.Zso_Space, Format.Size(NeededBytes), Format.Size(_freeBytes));

    /// <summary>Some row is checked and, when the free space is known, the checked ones fit.</summary>
    public bool CanConfirm => Rows.Any(r => r.Checked) && (_freeBytes < 0 || NeededBytes <= _freeBytes);

    /// <summary>The .zso files whose box is checked, in the order of the list.</summary>
    public IReadOnlyList<LibraryZso> Chosen => Rows.Where(r => r.Checked).Select(r => r.Zso).ToList();

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LibraryZsoRow.Checked)) return;
        OnPropertyChanged(nameof(SpaceText));
        OnPropertyChanged(nameof(CanConfirm));
    }
}

/// <summary>One line of the choice window.</summary>
public sealed partial class LibraryZsoRow : ObservableObject
{
    public LibraryZsoRow(LibraryZso zso)
    {
        Zso = zso;
        _checked = zso.Problem is null;
    }

    public LibraryZso Zso { get; }
    public string Name => Zso.Name;

    /// <summary>"303 MB → ISO de 518 MB".</summary>
    public string SizeText => string.Format(Format.Culture, Strings.Zso_Sizes, Format.Size(Zso.ZsoBytes), Format.Size(Zso.IsoBytes));

    /// <summary>Why this .zso cannot be converted; null when it can.</summary>
    public string? Problem => Zso.Problem;

    public bool CanConvert => Zso.Problem is null;

    private bool _checked;

    /// <summary>The box; a row that cannot be converted stays unchecked.</summary>
    public bool Checked
    {
        get => _checked;
        set => SetProperty(ref _checked, value && CanConvert);
    }
}
