using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Client;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The preview of "Padronizar nomes": one row per game whose name is not the standard one, each with a box that starts
/// checked. Choosing renames nothing: the caller renames the <see cref="Chosen"/> rows.
/// </summary>
public sealed class NameFixesViewModel
{
    public NameFixesViewModel(IReadOnlyList<NameFix> fixes) =>
        Rows = fixes.Select(f => new NameFixRow(f)).ToList();

    public IReadOnlyList<NameFixRow> Rows { get; }

    /// <summary>The fixes whose box is checked, in the order of the list.</summary>
    public IReadOnlyList<NameFix> Chosen => Rows.Where(r => r.Checked).Select(r => r.Fix).ToList();
}

/// <summary>One line of the preview.</summary>
public sealed partial class NameFixRow(NameFix fix) : ObservableObject
{
    public NameFix Fix { get; } = fix;
    public string CurrentName { get; } = fix.CurrentName;
    public string ProposedName { get; } = fix.ProposedName;
    public string Reason { get; } = fix.Reason;

    [ObservableProperty] public partial bool Checked { get; set; } = true;
}
