using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The choice window of "Converter vários…": one row per ISO or ZSO of the stick, all unchecked at first, the buttons that check
/// every ISO or every ZSO, and the free space the checked ones need. Choosing converts nothing: the caller converts
/// <see cref="Chosen"/>, in that order.
/// </summary>
public sealed partial class ConvertManyViewModel : ObservableObject
{
    private readonly long _freeBytes;
    private bool _checkingMany;

    public ConvertManyViewModel(IReadOnlyList<(InstalledGameViewModel Game, StickConversion Plan)> games, long freeBytes)
    {
        _freeBytes = freeBytes;
        Rows = games.Select(g => new ConvertManyRow(g.Game, g.Plan)).ToList();
        foreach (var row in Rows) row.PropertyChanged += OnRowChanged;
    }

    public IReadOnlyList<ConvertManyRow> Rows { get; }

    /// <summary>
    /// The checked games in the order they are converted: first the ones that shrink (ISO to ZSO), the smallest first, so that
    /// each one leaves more room for the next; then the ones that grow.
    /// </summary>
    public IReadOnlyList<ConvertManyRow> Chosen =>
        Rows.Where(r => r.Checked).OrderByDescending(r => r.Plan.ToZso).ThenBy(r => r.Plan.IsoBytes).ToList();

    /// <summary>
    /// The most free space the checked games may ask for at one moment. The old file goes before the next game starts, so only
    /// one new file is extra at a time; what a ZSO to ISO grew stays taken, and what a compression may free is not counted on.
    /// </summary>
    private long NeededBytes
    {
        get
        {
            long grown = 0, most = 0;
            foreach (var row in Chosen)
            {
                most = Math.Max(most, grown + row.NeededBytes);
                if (!row.Plan.ToZso) grown += Math.Max(0, row.Plan.IsoBytes - row.Plan.Game.SizeBytes);
            }
            return most;
        }
    }

    private bool Fits => NeededBytes <= _freeBytes;

    /// <summary>The whole choice does not surely fit, but compressing starts by what fits and frees room as it goes.</summary>
    private bool MayFit => Chosen is [{ Plan.ToZso: true } first, ..] && first.NeededBytes <= _freeBytes;

    /// <summary>Some game is checked and at least the first one fits.</summary>
    public bool CanConfirm => Rows.Any(r => r.Checked) && (Fits || MayFit);

    public string CountText => Rows.Count(r => r.Checked) switch
    {
        0 => Strings.ConvertMany_CountNone,
        1 => Strings.ConvertMany_CountOne,
        var n => string.Format(Format.Culture, Strings.ConvertMany_CountMany, n),
    };

    /// <summary>"Precisa de até X livres no pendrive (tem Y)." and what to expect when it is tight; empty with nothing checked.</summary>
    public string SpaceText
    {
        get
        {
            if (!Rows.Any(r => r.Checked)) return "";
            var space = string.Format(Format.Culture, Strings.ConvertMany_Space, Format.Size(NeededBytes), Format.Size(_freeBytes));
            return Fits ? space : $"{space} {(MayFit ? Strings.ConvertMany_SpaceTight : Strings.ConvertMany_SpaceShort)}";
        }
    }

    /// <summary>The OPL 1.2 notice while some checked game goes to ZSO; null otherwise.</summary>
    public string? ZsoNote => Rows.Any(r => r.Checked && r.Plan.ToZso) ? Strings.Games_ZsoNote : null;

    [RelayCommand] private void CheckIsos() => Check(r => r.Plan.ToZso);
    [RelayCommand] private void CheckZsos() => Check(r => !r.Plan.ToZso);
    [RelayCommand] private void CheckNone() => Check(_ => false);

    /// <summary>Checks exactly the rows asked for; the others are unchecked, so the two directions never mix by accident.</summary>
    private void Check(Func<ConvertManyRow, bool> wanted)
    {
        _checkingMany = true;
        foreach (var row in Rows) row.Checked = wanted(row);
        _checkingMany = false;
        RaiseTotals();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConvertManyRow.Checked) && !_checkingMany) RaiseTotals();
    }

    private void RaiseTotals()
    {
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(SpaceText));
        OnPropertyChanged(nameof(ZsoNote));
        OnPropertyChanged(nameof(CanConfirm));
    }
}

/// <summary>One game of the window.</summary>
public sealed class ConvertManyRow(InstalledGameViewModel game, StickConversion plan) : ObservableObject
{
    public InstalledGameViewModel Game { get; } = game;
    public StickConversion Plan { get; } = plan;

    public string Name => Game.Title;
    public string DirectionText => Plan.ToZso ? Strings.ConvertMany_ToZso : Strings.ConvertMany_ToIso;

    /// <summary>The size of the file; for a ZSO also the ISO it turns into ("2,1 GB → ISO de 4,3 GB").</summary>
    public string SizeText => Plan.ToZso || Plan.Problem is not null
        ? Format.Size(Plan.Game.SizeBytes)
        : string.Format(Format.Culture, Strings.ConvertMany_SizeToIso, Format.Size(Plan.Game.SizeBytes), Format.Size(Plan.IsoBytes));

    /// <summary>Free space this game needs while it is converted.</summary>
    public long NeededBytes => Plan.IsoBytes + CopyPlanner.SpareBytes;

    /// <summary>Why it cannot be converted, or that it does not fit right now; null when there is nothing to say.</summary>
    public string? Note => Plan.Problem
        ?? (Plan.NoSpace is null ? null : string.Format(Format.Culture, Strings.ConvertMany_NoSpaceNow, Format.Size(NeededBytes)));

    /// <summary>Lack of space does not lock the box: the smaller games may free enough.</summary>
    public bool CanConvert => Plan.Problem is null;

    private bool _checked;

    public bool Checked
    {
        get => _checked;
        set => SetProperty(ref _checked, value && CanConvert);
    }
}
