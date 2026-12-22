using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Client;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The "Limpar sobras" window: one row per leftover with a box (memory cards start unchecked), and the total of the
/// checked ones. Choosing deletes nothing: the caller asks once more and then deletes the <see cref="Chosen"/> rows.
/// </summary>
public sealed class LeftoversViewModel : ObservableObject
{
    public LeftoversViewModel(IReadOnlyList<Leftover> found)
    {
        Rows = found.Select(l => new LeftoverRow(l)).ToList();
        foreach (var r in Rows) r.PropertyChanged += OnRowChanged;
    }

    public IReadOnlyList<LeftoverRow> Rows { get; }

    /// <summary>The items whose box is checked, in the order of the list.</summary>
    public IReadOnlyList<Leftover> Chosen => Rows.Where(r => r.Checked).Select(r => r.Item).ToList();

    /// <summary>At least one box is checked (the window's "Apagar marcados" needs it).</summary>
    public bool HasChosen => Rows.Any(r => r.Checked);

    /// <summary>A memory card is among the checked items.</summary>
    public bool ChosenHasCards => Rows.Any(r => r.Checked && r.IsCard);

    /// <summary>"3 itens marcados · 12 MB".</summary>
    public string TotalText
    {
        get
        {
            var chosen = Rows.Where(r => r.Checked).ToList();
            var size = SizeOf(chosen.Sum(r => r.Item.SizeBytes));
            return chosen.Count == 1
                ? string.Format(Format.Culture, Strings.Leftovers_TotalOne, size)
                : string.Format(Format.Culture, Strings.Leftovers_TotalMany, chosen.Count, size);
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LeftoverRow.Checked)) return;
        OnPropertyChanged(nameof(TotalText));
        OnPropertyChanged(nameof(ChosenHasCards));
        OnPropertyChanged(nameof(HasChosen));
    }

    /// <summary>Like <see cref="Format.Size"/>, but small files (the art) show in KB instead of "0 MB".</summary>
    internal static string SizeOf(long bytes) =>
        bytes < 1024 * 1024 ? (bytes / 1024.0).ToString("0", Format.Culture) + " KB" : Format.Size(bytes);
}

/// <summary>One line of the window.</summary>
public sealed partial class LeftoverRow(Leftover item) : ObservableObject
{
    public Leftover Item { get; } = item;

    [ObservableProperty] public partial bool Checked { get; set; } = item.CheckedByDefault;

    public bool IsCard => Item.Kind is LeftoverKind.Vmc or LeftoverKind.Ps1Card;

    public string KindText { get; } = item.Kind switch
    {
        LeftoverKind.Art => Strings.Leftovers_KindArt,
        LeftoverKind.Cfg => Strings.Leftovers_KindCfg,
        LeftoverKind.Cht => Strings.Leftovers_KindCht,
        LeftoverKind.Vmc => Strings.Leftovers_KindVmc,
        _ => Strings.Leftovers_KindPs1Card,
    };

    public string Name { get; } = Path.GetFileName(item.Path.TrimEnd('\\', '/'));
    public string SizeText { get; } = LeftoversViewModel.SizeOf(item.SizeBytes);

    /// <summary>Warns that the item may hold saved games; empty for the others.</summary>
    public string Note { get; } = item.Kind is LeftoverKind.Vmc or LeftoverKind.Ps1Card ? Strings.Leftovers_CardNote : "";
}
