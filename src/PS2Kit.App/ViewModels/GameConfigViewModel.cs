using PS2Kit.App.Errors;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.Client;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;

namespace PS2Kit.App.ViewModels;

/// <summary>One line of the memory-card list: name and size, with the reason when the card cannot be used.</summary>
public sealed record VmcRow(string Name, string Label, bool Selectable, bool Fragmented = false)
{
    public static VmcRow From(VmcEntry e)
    {
        var size = string.Format(Format.Culture, Strings.Config_VmcSizeMb, e.SizeMb);
        if (!e.Valid) return new VmcRow(e.Name, $"{e.Name} – {Strings.Config_VmcInvalid}", false);
        if (e.Fragmented) return new VmcRow(e.Name, $"{e.Name} – {size} {Strings.Config_VmcFragmentedLabel}", false, true);
        return new VmcRow(e.Name, $"{e.Name} – {size}", true);
    }
}

/// <summary>One compatibility mode of the "Configurar jogo" window: a box, its name and a short hint.</summary>
public sealed partial class CompatModeRow(int bit, string name, string hint, bool isOn) : ObservableObject
{
    public int Bit { get; } = bit;
    public string Name { get; } = name;
    public string Hint { get; } = hint;

    [ObservableProperty] public partial bool IsOn { get; set; } = isOn;
}

/// <summary>
/// The "Configurar jogo" window: compatibility modes, the two memory-card slots (with a small area to create one),
/// video (GSM), cheats on/off and the info the OPL theme shows. It only edits a copy; the caller writes
/// <see cref="Result"/> (or removes the file when <see cref="RemoveRequested"/>).
/// </summary>
public sealed partial class GameConfigViewModel : ObservableObject
{
    private readonly Func<string, int, Task<VmcEntry>> _createVmc;
    private readonly string _code;

    /// <param name="title">The game's name.</param>
    /// <param name="createVmc">Creates a memory card of that name and size (MB) on the stick; throws with a message ready to show.</param>
    public GameConfigViewModel(string title, GameCode code, GameConfigData data, bool isExFat,
        Func<string, int, Task<VmcEntry>> createVmc)
    {
        _createVmc = createVmc;
        _code = code.Value;
        WindowTitle = string.Format(Format.Culture, Strings.Config_Title, title, code.Value);
        CanRemove = data.Exists;
        ExFatNote = isExFat ? VmcStore.ExFatText : null;
        CheatCount = data.CheatCount;
        var s = data.Settings;

        Modes = GameSettings.Modes.Select(m => new CompatModeRow(m.Bit, m.Name, m.Hint, (s.CompatModes & m.Bit) != 0)).ToList();

        foreach (var v in data.Vmcs)
            if (!HasRow(v.Name)) Vmcs.Add(VmcRow.From(v));
        // A card the file names but the list does not show stays choosable, so saving never drops it silently.
        foreach (var name in new[] { s.Vmc1, s.Vmc2 })
            if (!string.IsNullOrEmpty(name) && !HasRow(name)) Vmcs.Add(new VmcRow(name, $"{name} – {Strings.Config_VmcMissing}", true));

        Vmc1Use = !string.IsNullOrEmpty(s.Vmc1);
        Vmc1Name = s.Vmc1;
        Vmc2Use = !string.IsNullOrEmpty(s.Vmc2);
        Vmc2Name = s.Vmc2;
        Vmc1NewName = _code + "_0";
        Vmc2NewName = _code + "_1";

        Gsm = s.Gsm;
        GsmMode = s.GsmMode;
        GsmX = s.GsmX;
        GsmY = s.GsmY;
        GsmFieldFix = s.GsmFieldFix;

        Cheats = s.Cheats;
        // Only used when cheats are on: turning them on starts with "choose on the PS2" (just the master code is on).
        CheatsChoose = s.Cheats != Choice3.On || s.CheatsChoose;

        Genre = s.Genre;
        Release = s.Release;
        Developer = s.Developer;
        Description = s.Description;
    }

    public string WindowTitle { get; }

    /// <summary>The settings window can offer "Remover configuração" only when there is a file.</summary>
    public bool CanRemove { get; }

    public IReadOnlyList<CompatModeRow> Modes { get; }

    public IReadOnlyList<string> GsmModeNames => GameSettings.GsmModeNames;
    public int[] VmcSizes => VmcImage.Sizes;

    /// <summary>Every card in the <c>VMC</c> folder (invalid and fragmented ones too, shown but not choosable), plus any the file names.</summary>
    public ObservableCollection<VmcRow> Vmcs { get; } = [];

    /// <summary>What to do about fragmented cards (shown in the memory-card section) when any card in the list is fragmented; null otherwise.</summary>
    public string? VmcFragmentedNote => Vmcs.Any(r => r.Fragmented) ? VmcStore.FragmentedText : null;

    private bool HasRow(string name) => Vmcs.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>"Em pendrive exFAT..." when the drive is exFAT; null otherwise.</summary>
    public string? ExFatNote { get; }

    // ---- Memory cards

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Vmc1NotUse), nameof(CanSave), nameof(VmcWarning))]
    public partial bool Vmc1Use { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave), nameof(VmcWarning))]
    public partial string? Vmc1Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Vmc2NotUse), nameof(CanSave), nameof(VmcWarning))]
    public partial bool Vmc2Use { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave), nameof(VmcWarning))]
    public partial string? Vmc2Name { get; set; }

    public bool Vmc1NotUse
    {
        get => !Vmc1Use;
        set { if (value) Vmc1Use = false; }
    }

    public bool Vmc2NotUse
    {
        get => !Vmc2Use;
        set { if (value) Vmc2Use = false; }
    }

    [ObservableProperty] public partial string Vmc1NewName { get; set; } = "";
    [ObservableProperty] public partial string Vmc2NewName { get; set; } = "";
    [ObservableProperty] public partial int Vmc1NewSize { get; set; } = 8;
    [ObservableProperty] public partial int Vmc2NewSize { get; set; } = 8;

    /// <summary>Why the last "Criar" did not work, ready to show in the window; null otherwise.</summary>
    [ObservableProperty] public partial string? VmcError { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave), nameof(CanLeave), nameof(CanRemoveNow))]
    [NotifyCanExecuteChangedFor(nameof(CreateVmc1Command), nameof(CreateVmc2Command), nameof(EditCheatsCommand), nameof(RemoveCommand))]
    public partial bool IsCreating { get; private set; }

    private string? EffectiveVmc1 => Vmc1Use && !string.IsNullOrEmpty(Vmc1Name) ? Vmc1Name : null;
    private string? EffectiveVmc2 => Vmc2Use && !string.IsNullOrEmpty(Vmc2Name) ? Vmc2Name : null;

    private bool SameVmc => EffectiveVmc1 is { } a && EffectiveVmc2 is { } b && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public string? VmcWarning => SameVmc ? Strings.Config_SameVmc : null;

    /// <summary>The window can be saved: both slots are not the same card, no card is being created, and X and Y of the video are numbers.</summary>
    public bool CanSave => !SameVmc && !IsCreating && GsmOffsetError is null;

    /// <summary>The window can be closed (Cancelar, Esc, X, Remover, Editar cheats): not while a card is being created, so an error is not lost.</summary>
    public bool CanLeave => !IsCreating;

    public bool CanRemoveNow => CanRemove && !IsCreating;

    private bool CanCreate() => !IsCreating;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateVmc1() => CreateVmcAsync(Vmc1NewName, Vmc1NewSize, slot: 1);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateVmc2() => CreateVmcAsync(Vmc2NewName, Vmc2NewSize, slot: 2);

    private async Task CreateVmcAsync(string name, int sizeMb, int slot)
    {
        name = (name ?? "").Trim();
        if (VmcStore.NameProblem(name) is { } problem) { VmcError = problem; return; }
        if (HasRow(name)) { VmcError = VmcStore.ExistsText; return; }

        VmcError = null;
        IsCreating = true;
        try
        {
            var entry = await _createVmc(name, sizeMb);
            Vmcs.Add(VmcRow.From(entry));
            if (slot == 1) { Vmc1Name = entry.Name; Vmc1Use = true; }
            else { Vmc2Name = entry.Name; Vmc2Use = true; }
        }
        catch (Exception e) when (e is StickEditException or ArgumentException or InvalidOperationException)
        {
            VmcError = ErrorReporter.Banner(e, VmcStore.CreateFailedText);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            VmcError = ErrorReporter.Banner(e, VmcStore.CreateFailedText);
        }
        finally
        {
            IsCreating = false;
        }
    }

    // ---- Video (GSM)

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GsmFollow), nameof(GsmOn), nameof(GsmOff), nameof(GsmDetailsEnabled), nameof(GsmOffsetError), nameof(CanSave))]
    public partial Choice3 Gsm { get; set; }

    public bool GsmFollow { get => Gsm == Choice3.FollowGeneral; set { if (value) Gsm = Choice3.FollowGeneral; } }
    public bool GsmOn { get => Gsm == Choice3.On; set { if (value) Gsm = Choice3.On; } }
    public bool GsmOff { get => Gsm == Choice3.Off; set { if (value) Gsm = Choice3.Off; } }
    public bool GsmDetailsEnabled => Gsm == Choice3.On;

    [ObservableProperty] public partial int GsmMode { get; set; }
    [ObservableProperty] public partial int GsmX { get; set; }
    [ObservableProperty] public partial int GsmY { get; set; }

    private string? _gsmXText;
    private string? _gsmYText;

    /// <summary>X as typed in its box. A whole number from -100 to 100 goes to <see cref="GsmX"/>; anything else is said in <see cref="GsmOffsetError"/>.</summary>
    public string GsmXText
    {
        get => _gsmXText ?? GsmX.ToString(Format.Culture);
        set => SetOffsetText(ref _gsmXText, value, v => GsmX = v, nameof(GsmXText));
    }

    /// <summary>The same for Y.</summary>
    public string GsmYText
    {
        get => _gsmYText ?? GsmY.ToString(Format.Culture);
        set => SetOffsetText(ref _gsmYText, value, v => GsmY = v, nameof(GsmYText));
    }

    /// <summary>Why X or Y cannot be saved as typed (only while "Forçar modo de vídeo" is on, the only case that uses them); null otherwise.</summary>
    public string? GsmOffsetError =>
        GsmDetailsEnabled && (ParseOffset(GsmXText) is null || ParseOffset(GsmYText) is null) ? Strings.Config_GsmOffsetError : null;

    private void SetOffsetText(ref string? field, string? value, Action<int> apply, string name)
    {
        field = value ?? "";
        if (ParseOffset(field) is { } number) apply(number);
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(GsmOffsetError));
        OnPropertyChanged(nameof(CanSave));
    }

    /// <summary>A whole number from -100 to 100 (the typographic minus sign counts as "-"); null for anything else, empty included.</summary>
    internal static int? ParseOffset(string? text) =>
        int.TryParse((text ?? "").Trim().Replace('\u2212', '-'), System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out var number) && number is >= -100 and <= 100
            ? number
            : null;
    [ObservableProperty] public partial bool GsmFieldFix { get; set; }

    // ---- Cheats

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheatsFollow), nameof(CheatsOn), nameof(CheatsOff), nameof(CheatsDetailsEnabled))]
    public partial Choice3 Cheats { get; set; }

    public bool CheatsFollow { get => Cheats == Choice3.FollowGeneral; set { if (value) Cheats = Choice3.FollowGeneral; } }
    public bool CheatsOn { get => Cheats == Choice3.On; set { if (value) Cheats = Choice3.On; } }
    public bool CheatsOff { get => Cheats == Choice3.Off; set { if (value) Cheats = Choice3.Off; } }
    public bool CheatsDetailsEnabled => Cheats == Choice3.On;

    /// <summary>True = the player picks the cheats on the PS2 screen; false = all of them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheatsAll))]
    public partial bool CheatsChoose { get; set; }

    public bool CheatsAll { get => !CheatsChoose; set { if (value) CheatsChoose = false; } }

    public int CheatCount { get; }

    public string CheatCountText => CheatCount switch
    {
        0 => Strings.Config_CheatsNone,
        1 => Strings.Config_CheatsOne,
        _ => string.Format(Format.Culture, Strings.Config_CheatsMany, CheatCount),
    };

    // ---- Info shown by the OPL theme

    [ObservableProperty] public partial string? Genre { get; set; }
    [ObservableProperty] public partial string? Release { get; set; }
    [ObservableProperty] public partial string? Developer { get; set; }
    [ObservableProperty] public partial string? Description { get; set; }

    // ---- Answer

    /// <summary>"Remover configuração" was chosen: the caller deletes the file (after asking) instead of saving.</summary>
    public bool RemoveRequested { get; private set; }

    /// <summary>What the window currently says, as the settings to write.</summary>
    public GameSettings Result => new()
    {
        CompatModes = Modes.Where(m => m.IsOn).Sum(m => m.Bit),
        Vmc1 = EffectiveVmc1,
        Vmc2 = EffectiveVmc2,
        Gsm = Gsm,
        GsmMode = Math.Clamp(GsmMode, 0, GameSettings.GsmModeNames.Count - 1),
        GsmX = Math.Clamp(GsmX, -100, 100),
        GsmY = Math.Clamp(GsmY, -100, 100),
        GsmFieldFix = GsmFieldFix,
        Cheats = Cheats,
        CheatsChoose = CheatsChoose,
        Genre = Clean(Genre),
        Release = Clean(Release),
        Developer = Clean(Developer),
        Description = Clean(Description),
    };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>"Editar cheats…" was chosen: the window closes like Cancelar and the caller opens the cheat editor of this game.</summary>
    public bool OpenCheatsRequested { get; private set; }

    /// <summary>The "Editar cheats…" button. What was changed in this window and not saved is dropped (the button says so).</summary>
    [RelayCommand(CanExecute = nameof(CanLeave))]
    private void EditCheats() => OpenCheatsRequested = true;

    /// <summary>The "Remover configuração" button; the window then closes as if saved (the caller sees <see cref="RemoveRequested"/>).</summary>
    [RelayCommand(CanExecute = nameof(CanRemoveNow))]
    private void Remove() => RemoveRequested = true;
}
