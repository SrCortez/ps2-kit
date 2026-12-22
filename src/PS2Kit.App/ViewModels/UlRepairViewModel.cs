using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The window "Consertar a lista de jogos em partes". It is the simulation: every box and every letter typed recomputes, with
/// <see cref="UlRepair.Preview"/>, what would be written. Nothing here touches the drive; the caller writes <see cref="Choices"/>.
/// </summary>
public sealed partial class UlRepairViewModel : ObservableObject
{
    private readonly UlRepairPlan _plan;

    public UlRepairViewModel(UlRepairPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _plan = plan;
        Rows = plan.Rows.Select(r => new UlRepairLine(r, plan, Refresh)).ToList();
        TrailingText = plan.TrailingBytes > 0 ? string.Format(Format.Culture, Strings.UlFix_Trailing, plan.TrailingBytes) : "";
        Refresh();
    }

    public IReadOnlyList<UlRepairLine> Rows { get; }

    /// <summary>"Entram: … · Corrigidos: … · Saem: … · Sem mudança: … · Arquivos renomeados: …".</summary>
    [ObservableProperty] public partial string SummaryText { get; private set; } = "";

    /// <summary>"Como a lista vai ficar": one line per game of the new ul.cfg.</summary>
    [ObservableProperty] public partial IReadOnlyList<string> PreviewLines { get; private set; } = [];

    /// <summary>Why "Gravar a lista" is off; null when it can be pressed or when simply nothing is chosen.</summary>
    [ObservableProperty] public partial string? RefusalText { get; private set; }

    [ObservableProperty] public partial bool CanConfirm { get; private set; }

    /// <summary>Loose bytes at the end of ul.cfg go away on writing; empty when there are none.</summary>
    public string TrailingText { get; }

    public bool HasTrailing => TrailingText.Length > 0;

    /// <summary>
    /// The checked lines. A line whose name can be edited always carries the name shown, so what is written is what was seen even
    /// if the title base answers differently when the drive is examined again.
    /// </summary>
    public IReadOnlyList<UlChoice> Choices =>
        Rows.Where(l => l.CanCheck && l.Checked).Select(l => new UlChoice(l.Row, l.CanEditName ? l.NameText : null)).ToList();

    private void Refresh()
    {
        var chosen = Rows.Where(l => l.CanCheck && l.Checked).ToList();
        var p = UlRepair.Preview(_plan, Choices);
        for (int i = 0; i < Rows.Count; i++)
        {
            var at = chosen.IndexOf(Rows[i]);
            Rows[i].Show(at >= 0 ? p.RowRefusals.GetValueOrDefault(at) : null);
        }
        SummaryText = string.Format(Format.Culture, Strings.UlFix_Summary, p.Added, p.Fixed, p.Dropped, p.Unchanged, p.Renames.Count);
        PreviewLines = p.Lines.Select(Line).ToList();
        RefusalText = p.Refusal;
        CanConfirm = p.Refusal is null && (chosen.Count > 0 || _plan.TrailingBytes > 0);
    }

    private static string Line(UlListLine l) => l.Parts == 1
        ? string.Format(Format.Culture, Strings.UlFix_LineOne, l.Name, l.Code, MediaName(l.Media))
        : string.Format(Format.Culture, Strings.UlFix_Line, l.Name, l.Code, l.Parts, MediaName(l.Media));

    internal static string MediaName(byte media) => media switch
    {
        (byte)DiscMedia.CD => "CD",
        (byte)DiscMedia.DVD => "DVD",
        _ => Strings.UlFix_MediaUnknown,
    };
}

/// <summary>One line of the repair window: a box, the name (editable only when the name is part of the repair) and what will be done.</summary>
public sealed partial class UlRepairLine : ObservableObject
{
    private readonly Action _changed;
    private readonly UlRawRecord? _record;

    internal UlRepairLine(UlRepairRow row, UlRepairPlan plan, Action changed)
    {
        Row = row;
        _changed = changed;
        CanCheck = row.CanChoose;
        CanEditName = row.NameIsEditable;
        _checked = row.CanChoose && row.Checked;
        _nameText = row.Name?.Text ?? row.Title;
        CodeText = row.Code?.Value
            ?? (row.RecordIndex is { } i && i < plan.Records.Count ? plan.Records[i].CodeText : row.Set?.Set.Code.Value ?? "");
        SizeText = row.Set is { } s ? Size(s) : "";
        _record = row.RecordIndex is { } r && r < plan.Records.Count ? plan.Records[r] : null;
    }

    public UlRepairRow Row { get; }

    public bool CanCheck { get; }
    public bool CanEditName { get; }
    public string CodeText { get; }

    /// <summary>"4,3 GB em 5 partes, DVD"; empty for a record with no parts.</summary>
    public string SizeText { get; }

    private bool _checked;

    /// <summary>"Gravar". A locked line stays unchecked.</summary>
    public bool Checked
    {
        get => _checked;
        set
        {
            if (!CanCheck || _checked == value) return;
            _checked = value;
            OnPropertyChanged();
            _changed();
        }
    }

    private string _nameText;

    /// <summary>The name of the game in the list; typed only on lines with <see cref="CanEditName"/>.</summary>
    public string NameText
    {
        get => _nameText;
        set
        {
            value ??= "";
            if (!CanEditName || _nameText == value) return;
            _nameText = value;
            OnPropertyChanged();
            _changed();
        }
    }

    /// <summary>"O que será feito": the action, or why the line is locked, or why it cannot be written as it is.</summary>
    [ObservableProperty] public partial string ActionText { get; private set; } = "";

    /// <summary>The line, as it is now, would stop the writing.</summary>
    [ObservableProperty] public partial bool IsRefused { get; private set; }

    internal void Show(string? refusal)
    {
        IsRefused = refusal is not null;
        ActionText = refusal ?? Action();
    }

    private string Action()
    {
        if (!CanCheck) return Row.Blocked ?? "";
        switch (Row.Kind)
        {
            case UlFixKind.Add or UlFixKind.MatchName:
            {
                var set = Row.Set!.Set;
                var name = UlNameFinder.FromTyped(set.NameCrc, Row.Code!.Value, NameText);
                if (name is null) return UlRepair.NameEmptyText;
                var add = Row.Kind == UlFixKind.Add;
                var text = name.Matches
                    ? (add ? Strings.UlFix_AddMatches : Strings.UlFix_FixNameMatches)
                    : string.Format(Format.Culture, add ? Strings.UlFix_AddRenames : Strings.UlFix_FixNameRenames, set.Parts.Count);
                if (Row.CodeChanges) text += " " + string.Format(Format.Culture, Strings.UlFix_CodeChanges, Row.Code.Value.Value);
                return text;
            }
            case UlFixKind.DropNoParts: return Strings.UlFix_DropNoParts;
            case UlFixKind.DropRepeated: return Strings.UlFix_DropRepeated;
            case UlFixKind.DropBroken: return Strings.UlFix_DropBroken;
            case UlFixKind.FixRecord:
            {
                var parts = new List<string>();
                if (Row.NewParts is { } n)
                    parts.Add(string.Format(Format.Culture, Strings.UlFix_FixParts, _record?.Parts ?? 0, n));
                if (Row.NewMedia is { } m)
                {
                    parts.Add(string.Format(Format.Culture, Strings.UlFix_FixMedia,
                        UlRepairViewModel.MediaName(_record?.Media ?? 0), UlRepairViewModel.MediaName((byte)m)));
                    if (m == DiscMedia.CD && !Row.Checked) parts.Add(Strings.UlFix_CdTip);
                }
                return string.Join(" ", parts);
            }
            default: return Row.Blocked ?? "";
        }
    }

    private static string Size(UlSetInspection s)
    {
        var size = Format.Size(s.Set.TotalBytes);
        var media = s.Media == DiscMedia.CD ? "CD" : "DVD";
        return s.Set.Parts.Count == 1
            ? string.Format(Format.Culture, Strings.UlFix_SizeOne, size, media)
            : string.Format(Format.Culture, Strings.UlFix_Size, size, s.Set.Parts.Count, media);
    }
}
