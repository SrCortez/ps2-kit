using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.ViewModels;

/// <summary>One line of the "Som e cenas" list.</summary>
public sealed record Ps1SoundChoice(Ps1SoundMode Value, string Text)
{
    /// <summary>What a screen reader says for the item: the text alone, not the record.</summary>
    public override string ToString() => Text;
}

/// <summary>
/// The "Configurar jogo de PS1" window: the POPStarter modes of <c>CHEATS.TXT</c> as choices, and every other line of the
/// file in a free field, as it was. It only answers (<see cref="Result"/>); the Games tab writes the file.
/// </summary>
public sealed partial class Ps1ConfigViewModel : ObservableObject
{
    public Ps1ConfigViewModel(string title, Ps1Config config)
    {
        WindowTitle = string.Format(Format.Culture, Strings.Ps1Cfg_Title, title);
        SoundChoices =
        [
            new(Ps1SoundMode.None, Strings.Ps1Cfg_SoundNone),
            new(Ps1SoundMode.Mode1, Strings.Ps1Cfg_Sound1),
            new(Ps1SoundMode.Mode2, Strings.Ps1Cfg_Sound2),
            new(Ps1SoundMode.Mode3, Strings.Ps1Cfg_Sound3),
            new(Ps1SoundMode.Mode5, Strings.Ps1Cfg_Sound5),
        ];
        var s = config.Settings;
        // More than one mode in the file: nothing is chosen, and Salvar waits for the person to choose.
        Sound = s.Sound is { } mode ? SoundChoices.FirstOrDefault(c => c.Value == mode) : null;
        FixImage = s.FixImage;
        FixStart = s.FixStart;
        HdTvFix = s.HdTvFix;
        Smooth = s.Smooth;
        // A text box breaks lines with "\r\n"; the result goes back to "\n".
        Other = s.Other.Replace("\n", "\r\n", StringComparison.Ordinal);
        GlobalNote = config.HasGlobal ? Strings.Ps1Cfg_GlobalNote : null;
        OptionsNote = config.OptionsDiffer ? Strings.Ps1Cfg_OptionsNote : null;
        LinesNote = config.LinesDiffer ? Strings.Ps1Cfg_LinesNote : null;
    }

    public string WindowTitle { get; }

    public IReadOnlyList<Ps1SoundChoice> SoundChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(CanSave), nameof(Result))]
    public partial Ps1SoundChoice? Sound { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Result))]
    public partial bool FixImage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Result))]
    public partial bool FixStart { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Result))]
    public partial bool HdTvFix { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Result))]
    public partial bool Smooth { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(CanSave), nameof(Result), nameof(IdleNote))]
    public partial string Other { get; set; } = "";

    /// <summary>There is a <c>POPS\CHEATS.TXT</c>, for every game, which the program never touches.</summary>
    public string? GlobalNote { get; }

    /// <summary>The options differ between the discs; the screen shows disc 1's, and saving a change makes them alike.</summary>
    public string? OptionsNote { get; }

    /// <summary>The other lines differ between the discs; the free field shows and changes only disc 1's.</summary>
    public string? LinesNote { get; }

    /// <summary>Lines of the free field that do nothing on the PS2 (no "$"); a warning only.</summary>
    public string? IdleNote => Ps1CheatsFile.IdleLines(Other) switch
    {
        0 => null,
        1 => Strings.Ps1Cfg_IdleOne,
        var n => string.Format(Format.Culture, Strings.Ps1Cfg_IdleMany, n),
    };

    /// <summary>Why Salvar is off (two modes that do not combine, or one typed in the free field); null when it can save.</summary>
    public string? Problem => Ps1CheatsFile.Problem(Result);

    public bool CanSave => Problem is null;

    public Ps1Settings Result => new(Sound?.Value, FixImage, FixStart, HdTvFix, Smooth,
        (Other ?? "").Replace("\r\n", "\n", StringComparison.Ordinal));
}
