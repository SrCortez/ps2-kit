using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.App.Services;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Snes;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The "Super Nintendo" section of the Apps tab (stage 14, hidden until the test on a PS2: it exists only while
/// <see cref="PendingFeatures.SuperNintendo"/> is on). Every write runs through the tab's own write (<see cref="AppsViewModel"/>):
/// the same busy state, progress, status and lock of the other tabs, and the same rules (<see cref="WriteRules"/>) in the backend.
/// Nothing is ever written in the folder of ROMs of the computer.
/// </summary>
public sealed partial class SnesViewModel : ObservableObject
{
    private readonly AppsViewModel _host;
    private readonly ISnesBackend _backend;
    private readonly IDialogService _dialogs;

    internal SnesViewModel(AppsViewModel host, ISnesBackend backend, IDialogService dialogs)
    {
        _host = host;
        _backend = backend;
        _dialogs = dialogs;
        Folder = backend.LoadFolder();
        _subfolders = backend.LoadSubfolders();
        _root = host.Target?.Root;
        host.PropertyChanged += OnHostChanged;
    }

    /// <summary>The ROMs of the chosen folder of the computer.</summary>
    public ObservableCollection<SnesRow> Roms { get; } = new();

    /// <summary>The Super Nintendo games of this program on the stick.</summary>
    public ObservableCollection<SnesStickRow> OnStick { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderText))]
    public partial string? Folder { get; private set; }

    public string FolderText => Folder ?? Strings.Snes_NoFolder;

    private bool _subfolders;

    /// <summary>
    /// "Olhar também as subpastas" (ticked by default, kept in the settings): the ROMs of the folders inside the chosen one
    /// count too. Changing it reads the folder again.
    /// </summary>
    public bool Subfolders
    {
        get => _subfolders;
        set
        {
            if (_subfolders == value || !CanChangeSubfolders) { OnPropertyChanged(); return; }
            _subfolders = value;
            OnPropertyChanged();
            _backend.SaveSubfolders(value);
            if (Folder is { } folder) _ = ScanAsync(folder);
        }
    }

    /// <summary>The option waits while something is being written or read.</summary>
    public bool CanChangeSubfolders => _host.IsIdle && !IsScanning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WriteDisabledReason), nameof(RowDisabledReason), nameof(ItemDisabledReason), nameof(PatchDisabledReason),
        nameof(TranslateDisabledReason), nameof(OpenSiteDisabledReason), nameof(CreditsDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand), nameof(CoverCommand), nameof(PatchCommand), nameof(TranslateCommand),
        nameof(OpenSiteCommand), nameof(CreditsCommand))]
    public partial SnesRow? SelectedRom { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StickDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand), nameof(StickCoverCommand), nameof(RestoreSaveCommand))]
    public partial SnesStickRow? SelectedStickGame { get; set; }

    /// <summary>
    /// "Modo simples": only the ROMs, in the emulator's own folder, for the emulator's list (works with any OPL that opens apps).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpaceText), nameof(ItemDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand), nameof(CoverCommand))]
    public partial bool SimpleMode { get; set; }

    /// <summary>What the OPL of the stick means for these games; null when it opens them straight away.</summary>
    [ObservableProperty] public partial string? OplNotice { get; private set; }

    // ---- the emulator settings (snes9x\ps2.cfg of the stick)

    public IReadOnlyList<string> VideoModes { get; } =
        [Strings.Snes_VideoAuto, Strings.Snes_VideoNtsc, Strings.Snes_VideoPal, Strings.Snes_VideoNtsc240, Strings.Snes_VideoPal288, Strings.Snes_Video480p];

    public IReadOnlyList<string> Filters { get; } = [Strings.Snes_FilterSmooth, Strings.Snes_FilterSharp];

    /// <summary>Index 0 is automatic (-1), then 0 to 4 frames.</summary>
    public IReadOnlyList<string> Frameskips { get; } =
        [Strings.Snes_FrameskipAuto, "0", "1", "2", "3", "4"];

    public IReadOnlyList<string> Sounds { get; } = [Strings.Snes_SoundOff, Strings.Snes_SoundAccurate, Strings.Snes_SoundFast];

    public IReadOnlyList<string> Renderers { get; } = [Strings.Snes_RendererSoftware, Strings.Snes_RendererGs];

    [ObservableProperty] public partial int VideoMode { get; set; }
    [ObservableProperty] public partial int Filter { get; set; }
    [ObservableProperty] public partial int FrameskipIndex { get; set; }
    [ObservableProperty] public partial int Sound { get; set; } = 2;
    [ObservableProperty] public partial int Renderer { get; set; } = 1;

    private Snes9xConfig? _config;

    private bool CanUseDrive() => _host.HasDrive && _host.IsIdle;

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(AppsViewModel.HasDrive) or nameof(AppsViewModel.IsIdle) or nameof(AppsViewModel.Target))) return;
        // Another stick (not the same one read again, with other free bytes): a translation still downloading was asked for the old
        // picture of the screen.
        if (e.PropertyName == nameof(AppsViewModel.Target) && !string.Equals(_host.Target?.Root, _root, StringComparison.OrdinalIgnoreCase))
        {
            _root = _host.Target?.Root;
            _choices++;
        }
        Notify();
    }

    private void Notify()
    {
        ChooseFolderCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanChangeSubfolders));
        WriteCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        StickCoverCommand.NotifyCanExecuteChanged();
        RestoreSaveCommand.NotifyCanExecuteChanged();
        BackupSavesCommand.NotifyCanExecuteChanged();
        DownloadCoversCommand.NotifyCanExecuteChanged();
        SaveConfigCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        CoverCommand.NotifyCanExecuteChanged();
        PatchCommand.NotifyCanExecuteChanged();
        TranslateCommand.NotifyCanExecuteChanged();
        OpenSiteCommand.NotifyCanExecuteChanged();
        CreditsCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(PatchDisabledReason));
        OnPropertyChanged(nameof(TranslateDisabledReason));
        OnPropertyChanged(nameof(OpenSiteDisabledReason));
        OnPropertyChanged(nameof(CreditsDisabledReason));
        OnPropertyChanged(nameof(WriteDisabledReason));
        OnPropertyChanged(nameof(StickDisabledReason));
        OnPropertyChanged(nameof(CoversDisabledReason));
        OnPropertyChanged(nameof(DriveDisabledReason));
        OnPropertyChanged(nameof(RowDisabledReason));
        OnPropertyChanged(nameof(ItemDisabledReason));
        OnPropertyChanged(nameof(SpaceText));
    }

    // ---- reading

    /// <summary>The tab was opened: the folder kept in the settings is read again (only read).</summary>
    internal async Task OpenedAsync()
    {
        if (Folder is not null && Roms.Count == 0 && !IsScanning) await ScanAsync(Folder);
    }

    /// <summary>Called by the tab after each reading of the stick.</summary>
    internal async Task RefreshAsync(string root, IReadOnlyList<StickApp> apps)
    {
        OplNotice = OplArgv.TextOf(OplArgv.Check(apps));
        _emulatorOnStick = apps.Any(a => SnesEmulator.RecipeId.Equals(a.AppId, StringComparison.OrdinalIgnoreCase));
        IReadOnlyList<SnesInstalled> games;
        Snes9xConfig config;
        try
        {
            (games, config) = await Task.Run(() => (_backend.ReadStick(root), _backend.ReadConfig(root)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            games = [];
            config = Snes9xConfig.Read("");
        }
        OnStick.Clear();
        foreach (var game in games) OnStick.Add(new SnesStickRow(game));
        LoadConfig(config);
        MarkOnStick();
        OnPropertyChanged(nameof(StickEmptyText));
        OnPropertyChanged(nameof(SpaceText));
        BackupSavesCommand.NotifyCanExecuteChanged();
        DownloadCoversCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CoversDisabledReason));
    }

    private bool _emulatorOnStick;

    internal void Clear()
    {
        OnStick.Clear();
        OplNotice = null;
        _config = null;
        _emulatorOnStick = false;   // of the next stick nothing is known yet
        MarkOnStick();
        OnPropertyChanged(nameof(StickEmptyText));
        DownloadCoversCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CoversDisabledReason));
    }

    private void LoadConfig(Snes9xConfig config)
    {
        _config = config;
        VideoMode = config.VideoMode;
        Filter = config.Filter;
        FrameskipIndex = config.Frameskip + 1;
        Sound = config.Sound;
        Renderer = config.Renderer;
    }

    /// <summary>Marks the ROMs whose image (same size and CRC) already went to the stick.</summary>
    private void MarkOnStick()
    {
        // Same file name (as this program names it) and same size: the cheap guess for the list; the writing itself compares the bytes.
        foreach (var row in Roms)
        {
            var name = row.Problem is null ? SnesNames.RomFileName(row.Rom, new HashSet<string>(StringComparer.OrdinalIgnoreCase)) : null;
            var game = name is null ? null
                : OnStick.FirstOrDefault(g => g.FileName.Equals(name, StringComparison.OrdinalIgnoreCase) && g.Game.RomBytes == row.Rom.FileBytes);
            // What is there already is not written again unless the person ticks it.
            if (game is not null && !row.OnStick && row.CanSelect) row.Selected = false;
            row.OnStick = game is not null;
            row.CoverOnStick = game?.Game.HasCover == true;
        }
    }

    private int _scan;
    private CancellationTokenSource? _scanCts;

    /// <summary>The folder of ROMs is being read: the empty list must not say that there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    [NotifyCanExecuteChangedFor(nameof(CheckListCommand))]
    public partial bool IsScanning { get; private set; }

    private async Task ScanAsync(string folder)
    {
        var scan = ++_scan;
        _choices++;
        // The reading before this one stops where it is: its result would be thrown away.
        _scanCts?.Cancel();
        var cts = _scanCts = new CancellationTokenSource();
        IsScanning = true;
        IReadOnlyList<SnesRomInfo> roms;
        OnPropertyChanged(nameof(CanChangeSubfolders));
        var subfolders = Subfolders;
        try { roms = await Task.Run(() => _backend.Scan(folder, subfolders, cts.Token)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            roms = [];
        }
        catch (Exception e)
        {
            // Nothing else is expected here; if it comes, the section must not stay "reading" for good.
            roms = [];
            Errors.ErrorReporter.Record(e, Strings.Error_Unexpected);
        }
        finally
        {
            cts.Dispose();
            if (ReferenceEquals(_scanCts, cts)) _scanCts = null;
        }
        if (scan != _scan) return;   // another folder was chosen meanwhile: its reading is the one that counts
        IsScanning = false;
        OnPropertyChanged(nameof(CanChangeSubfolders));
        foreach (var row in Roms) row.PropertyChanged -= OnRowChanged;
        Roms.Clear();
        foreach (var rom in roms)
        {
            var row = new SnesRow(rom);
            row.PropertyChanged += OnRowChanged;
            Roms.Add(row);
        }
        MarkOnStick();
        ApplyKeptList();
        // The catalogue of translations is asked only now, when there are ROMs to look it up for (once in a run).
        if (Roms.Count > 0) _translations ??= LoadTranslationsAsync();
        if (_catalog is not null) ApplyOffers();
        Notify();
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>"Conferir com a lista": what the No-Intro list says of each ROM (under Situação), and a summary.</summary>
    [ObservableProperty] public partial string? ListNotice { get; private set; }

    /// <summary>True while the list is being downloaded.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckListCommand))]
    public partial bool IsGettingList { get; private set; }

    private bool CanCheckList() => !IsGettingList && !IsScanning && Roms.Any(r => r.Problem is null);

    /// <summary>Compares every ROM of the list with the No-Intro list: the kept one, or downloaded or chosen now. Reads nothing new.</summary>
    [RelayCommand(CanExecute = nameof(CanCheckList))]
    private async Task CheckListAsync()
    {
        IsGettingList = true;
        try
        {
            var prompt = new RomListPrompt(_dialogs, PS2Kit.Core.Redump.RomListKind.Snes, _backend.LoadRomList, _backend.DownloadRomListAsync,
                _backend.ImportRomList, m => ListNotice = m);
            if (await prompt.ObtainAsync() is not { } list) return;
            ListNotice = ApplyList(list);
        }
        finally { IsGettingList = false; }
    }

    /// <summary>After a folder is read: the kept list, when there is one, marks the rows at once (nothing is said when there is none).</summary>
    private void ApplyKeptList()
    {
        PS2Kit.Core.Redump.RedumpList? list;
        try { list = _backend.LoadRomList(); }
        catch (Exception e) when (e is PS2Kit.Core.Redump.RedumpListException or IOException or UnauthorizedAccessException) { list = null; }
        if (list is not null) ApplyList(list);
        CheckListCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Marks each row and returns the summary ("Das 16 ROMs, 12 são iguais…").</summary>
    private string ApplyList(PS2Kit.Core.Redump.RedumpList list)
    {
        int known = 0, different = 0;
        foreach (var row in Roms)
        {
            if (row.Problem is not null) { row.ListVerdict = null; continue; }
            row.ListVerdict = list.FindCrc(row.Rom.Crc32, row.Rom.RomBytes).Verdict;
            if (row.ListVerdict == PS2Kit.Core.Redump.RedumpVerdict.Known) known++; else different++;
        }
        var text = string.Format(Format.Culture, Strings.Snes_ListSummary, known + different, known);
        return different == 0 ? text : text + " " + string.Format(Format.Culture, Strings.Snes_ListDifferent, different);
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SnesRow.SelectedOffer) && ReferenceEquals(sender, SelectedRom))
        {
            TranslateCommand.NotifyCanExecuteChanged();
            OpenSiteCommand.NotifyCanExecuteChanged();
            CreditsCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(TranslateDisabledReason));
            OnPropertyChanged(nameof(OpenSiteDisabledReason));
            OnPropertyChanged(nameof(CreditsDisabledReason));
            return;
        }
        if (e.PropertyName is not nameof(SnesRow.Selected)) return;
        WriteCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(WriteDisabledReason));
        OnPropertyChanged(nameof(SpaceText));
    }

    /// <summary>Over "Jogos no pendrive" while it has no row.</summary>
    public string StickEmptyText => OnStick.Count > 0 ? "" : Strings.Snes_StickEmpty;

    /// <summary>Over the list while it has no row.</summary>
    public string EmptyText => Roms.Count > 0 ? "" : Folder is null ? Strings.Snes_EmptyNoFolder : IsScanning ? Strings.Snes_Scanning : Strings.Snes_EmptyFolder;

    [RelayCommand(CanExecute = nameof(CanChooseFolder))]
    private async Task ChooseFolderAsync()
    {
        var folder = _dialogs.PickFolder(Strings.Snes_PickFolderTitle);
        if (folder is null) return;
        Folder = folder;
        _backend.SaveFolder(folder);
        await ScanAsync(folder);
    }

    private bool CanChooseFolder() => _host.IsIdle;

    // ---- choices on a ROM (nothing is written until Gravar)

    private bool CanEditRow() => SelectedRom is { CanSelect: true } && _host.IsIdle;

    /// <summary>The name and the cover are of the item in OPL's list, which the simple mode does not make.</summary>
    private bool CanEditItem() => CanEditRow() && !SimpleMode;

    [RelayCommand(CanExecute = nameof(CanEditItem))]
    private void Rename()
    {
        if (SelectedRom is not { } row) return;
        var rename = RenameViewModel.ForSnes(row.Title);
        if (!_dialogs.AskRename(rename) || !rename.CanAccept) return;
        row.Title = rename.FinalName;
        row.Selected = true;   // a change only reaches the stick when the game is written
    }

    [RelayCommand(CanExecute = nameof(CanEditItem))]
    private void Cover()
    {
        if (SelectedRom is not { } row) return;
        var image = _dialogs.PickImage();
        if (image is null) return;
        row.CoverPath = image;
        row.Selected = true;
    }

    private bool CanPatch() => CanEditRow() && !IsDownloading;

    [RelayCommand(CanExecute = nameof(CanPatch))]
    private void Patch()
    {
        if (SelectedRom is not { } row) return;
        _choices++;
        if (row.PatchPath is not null)
        {
            // A second click takes the translation off (only the choice: nothing was written).
            if (!_dialogs.Confirm(string.Format(Format.Culture, Strings.Snes_PatchClearQuestion, row.Title))) return;
            row.PatchPath = null;
            row.ChosenTranslation = null;
            row.ReadMe = null;
            row.Title = TitleWithoutSuffix(row.Title);
            _host.Say(null);
            return;
        }
        var patch = _dialogs.PickFile(Strings.Snes_PickPatchTitle, Strings.Snes_PatchFilter);
        if (patch is null) return;
        var check = _backend.CheckPatch(patch, row.Rom);
        if (!check.Ok)
        {
            _host.Say(check.Problem, isError: true);
            return;
        }
        row.PatchPath = patch;
        row.ChosenTranslation = null;
        row.ReadMe = null;
        row.Selected = true;
        if (!row.Title.EndsWith(Strings.Snes_TranslatedSuffix, StringComparison.Ordinal)) row.Title += Strings.Snes_TranslatedSuffix;
        _host.Say(string.Format(Format.Culture, Strings.Snes_PatchChosen, row.Title));
    }

    // ---- the catalogue of translations (stage 15)

    private Task? _translations;
    private IReadOnlyList<CatalogTranslation>? _catalog;

    /// <summary>
    /// Every choice that can make a download in course point at the wrong game (another folder, another stick, another choice of
    /// translation): a download that ends after one of them is not applied.
    /// </summary>
    private int _choices;

    private CancellationTokenSource? _downloadCts;

    /// <summary>The stick of the last <see cref="AppsViewModel.Target"/> seen.</summary>
    private string? _root;

    /// <summary>For tests: the reading of the catalogue started by the first list of ROMs (done when none started).</summary>
    internal Task TranslationsLoaded => _translations ?? Task.CompletedTask;

    /// <summary>The catalogue has translations: the "Tradução" column and its buttons show. Otherwise the section is as in stage 14.</summary>
    [ObservableProperty] public partial bool HasCatalog { get; private set; }

    /// <summary>Why the catalogue could not be used, when the person can do something about it (update the program); null otherwise.</summary>
    [ObservableProperty] public partial string? TranslationNotice { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WriteDisabledReason), nameof(PatchDisabledReason), nameof(TranslateDisabledReason))]
    [NotifyCanExecuteChangedFor(nameof(TranslateCommand), nameof(PatchCommand), nameof(WriteCommand), nameof(CancelDownloadCommand))]
    public partial bool IsDownloading { get; private set; }

    [ObservableProperty] public partial string? DownloadText { get; private set; }

    [ObservableProperty] public partial double DownloadPercent { get; private set; }

    private async Task LoadTranslationsAsync()
    {
        TranslationList list;
        try { list = await _backend.TranslationsAsync(CancellationToken.None); }
        catch (Exception e) when (e is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            list = TranslationList.Unavailable;   // the backend does not throw; if it ever does, the section stays as in stage 14
        }
        _catalog = list.Entries;
        TranslationNotice = list.Notice;
        HasCatalog = list.Entries.Count > 0;
        ApplyOffers();
        Notify();
        // Without internet now: the next reading of the folder asks again, instead of waiting for the next start.
        if (list.State == TranslationListState.Unavailable) _translations = null;
    }

    private void ApplyOffers()
    {
        var all = _catalog ?? [];
        foreach (var row in Roms) row.SetOffers(row.Problem is null ? TranslationCatalog.For(all, row.Rom.Crc32) : []);
    }

    private bool CanTranslate() => CanEditRow() && !IsDownloading && SelectedRom?.SelectedOffer is { CanDownload: true };

    /// <summary>Downloads the chosen translation of the catalogue (to the program's cache), checks it against the ROM and chooses it.</summary>
    [RelayCommand(CanExecute = nameof(CanTranslate))]
    private async Task TranslateAsync()
    {
        if (SelectedRom is not { SelectedOffer: { CanDownload: true } offer } row) return;
        var choice = ++_choices;
        using var cts = new CancellationTokenSource();
        _downloadCts = cts;
        DownloadPercent = 0;
        DownloadText = string.Format(Format.Culture, Strings.Snes_Downloading, row.Title, 0);
        IsDownloading = true;
        PatchFile file;
        try
        {
            var progress = new UiProgress<double>(f =>
            {
                if (!ReferenceEquals(_downloadCts, cts)) return;   // a late report of a download that ended
                DownloadPercent = Math.Round(Math.Clamp(f, 0, 1) * 100);
                DownloadText = string.Format(Format.Culture, Strings.Snes_Downloading, row.Title, DownloadPercent);
            });
            file = await _backend.DownloadTranslationAsync(offer.Translation, progress, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            _host.Say(Strings.Snes_TranslationCancelled);
            return;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            // The texts of the Core say what to do (try again, or get it on the group's site); anything else gets the usual advice.
            _host.Say(ErrorReporter.Banner(e, Strings.Snes_TranslationFailed), isError: true);
            return;
        }
        finally
        {
            _downloadCts = null;
            IsDownloading = false;
            DownloadText = null;
            Notify();
        }
        if (cts.IsCancellationRequested)   // cancelled when the file had already arrived
        {
            _host.Say(Strings.Snes_TranslationCancelled);
            return;
        }
        if (choice != _choices || !Roms.Contains(row))
        {
            _host.Say(Strings.Snes_TranslationStale, isError: true);
            return;
        }
        var check = _backend.CheckPatch(file.PatchPath, row.Rom);
        if (!check.Ok)
        {
            _host.Say(check.Problem, isError: true);
            return;
        }
        row.PatchPath = file.PatchPath;
        row.ChosenTranslation = offer.Translation;
        row.ReadMe = file.ReadMe;
        row.Selected = true;   // a change only reaches the stick when the game is written
        if (!row.Title.EndsWith(Strings.Snes_TranslatedSuffix, StringComparison.Ordinal)) row.Title += Strings.Snes_TranslatedSuffix;
        _host.Say(string.Format(Format.Culture, Strings.Snes_CatalogChosen, offer.Translation.Group, row.Title));
    }

    private bool CanCancelDownload() => IsDownloading && _downloadCts is { IsCancellationRequested: false };

    [RelayCommand(CanExecute = nameof(CanCancelDownload))]
    private void CancelDownload()
    {
        _downloadCts?.Cancel();
        CancelDownloadCommand.NotifyCanExecuteChanged();
    }

    private bool CanOpenSite() => SelectedRom?.SelectedOffer?.Translation.Page is not null;

    [RelayCommand(CanExecute = nameof(CanOpenSite))]
    private void OpenSite()
    {
        if (SelectedRom?.SelectedOffer?.Translation.Page is { } page) _backend.OpenPage(page);
    }

    private bool CanShowCredits() => SelectedRom?.SelectedOffer is not null;

    /// <summary>Who made the translation, its version, site and authorization, and the read-me once it was downloaded.</summary>
    [RelayCommand(CanExecute = nameof(CanShowCredits))]
    private void Credits()
    {
        if (SelectedRom is not { SelectedOffer: { } offer } row) return;
        var t = offer.Translation;
        var lines = new List<string>
        {
            string.Format(Format.Culture, Strings.Snes_CreditsGame, t.Game),
            string.Format(Format.Culture, Strings.Snes_CreditsGroup, t.Group),
        };
        if (t.Version is { } version) lines.Add(string.Format(Format.Culture, Strings.Snes_CreditsVersion, version));
        if (t.Progress is { } progress) lines.Add(string.Format(Format.Culture, Strings.Snes_CreditsProgress, progress));
        if (t.Page is { } page) lines.Add(string.Format(Format.Culture, Strings.Snes_CreditsPage, page.AbsoluteUri));
        if (t.Authorization.Length > 0) lines.Add(string.Format(Format.Culture, Strings.Snes_CreditsAuthorization, t.Authorization));
        lines.Add("");
        if (row.ChosenTranslation != t) lines.Add(Strings.Snes_CreditsNotDownloaded);
        else if (row.ReadMe is null) lines.Add(Strings.Snes_CreditsNoReadMe);
        else
        {
            lines.Add(Strings.Snes_CreditsReadMe);
            lines.AddRange(row.ReadMe.Split('\n'));
        }
        _dialogs.ShowReport(Strings.Snes_CreditsTitle, lines);
    }

    private static string TitleWithoutSuffix(string title) =>
        title.EndsWith(Strings.Snes_TranslatedSuffix, StringComparison.Ordinal) ? title[..^Strings.Snes_TranslatedSuffix.Length] : title;

    // ---- writing

    private IReadOnlyList<SnesRow> Chosen => Roms.Where(r => r.Selected && r.CanSelect).ToList();

    private long BytesNeeded(IReadOnlyList<SnesRow> chosen) =>
        SimpleMode
            ? chosen.Sum(r => r.Rom.FileBytes + SnesInstaller.PerGameExtra) + (_emulatorOnStick ? 0 : _backend.EmulatorBytes)
            : SnesInstaller.BytesNeeded(chosen.Select(r => new SnesGame(r.Rom, r.Title)), _backend.EmulatorBytes);

    /// <summary>What the chosen games take on the stick and what it has free; empty when nothing is chosen or no stick.</summary>
    public string SpaceText
    {
        get
        {
            var chosen = Chosen;
            if (chosen.Count == 0 || _host.Target is not { } t) return "";
            return string.Format(Format.Culture, Strings.Snes_SpaceText, chosen.Count, Format.Size(BytesNeeded(chosen)), Format.Size(t.FreeBytes));
        }
    }

    private bool CanWrite() => CanUseDrive() && Chosen.Count > 0 && !IsDownloading;

    [RelayCommand(CanExecute = nameof(CanWrite))]
    private async Task WriteAsync()
    {
        if (_host.Target is not { } t) return;
        var chosen = Chosen;
        var needed = BytesNeeded(chosen);
        if (needed > t.FreeBytes)
        {
            _host.Say(string.Format(Format.Culture, Strings.Snes_NoRoom, Format.Size(needed), Format.Size(t.FreeBytes)), isError: true);
            return;
        }
        var games = chosen.Select(r => new SnesGame(r.Rom, r.Title, r.PatchPath)).ToList();
        var covers = chosen.Select(r => r.CoverPath).ToList();
        var simple = SimpleMode;
        var withEmulator = !_emulatorOnStick;
        var written = 0;
        await _host.RunWriteAsync(Strings.Progress_SnesWriting, true, async (progress, ct) =>
        {
            if (simple)
            {
                var count = await _backend.WriteSimpleAsync(t.Root, games, withEmulator, progress, ct);
                written = count;
                return string.Format(Format.Culture, Strings.Snes_WrittenSimple, count);
            }
            var done = new List<SnesInstalled>();
            var coverFailed = 0;
            var automatic = SnesCoverReport.None;
            try { await _backend.WriteAsync(t.Root, games, progress, ct, done.Add); }
            finally
            {
                // When one game stops the writing, the ones before it are on the stick and still get their covers.
                written = done.Count;
                await WriteCoversAsync();
            }
            var text = string.Format(Format.Culture, Strings.Snes_Written, done.Count);
            if (coverFailed > 0) text = $"{text} {string.Format(Format.Culture, Strings.Snes_CoverFailed, coverFailed)}";
            return AutoCoversText(automatic) is { } found ? $"{text} {found}" : text;

            async Task WriteCoversAsync()
            {
                var missing = new List<SnesCoverRequest>();
                for (var i = 0; i < done.Count; i++)
                {
                    // The image the person chose always wins; the others try the base of covers of other consoles.
                    if (covers[i] is not { } cover)
                    {
                        missing.Add(CoverRequest(chosen[i], done[i]));
                        continue;
                    }
                    try { await _backend.InstallCoverAsync(t.Root, done[i].ElfName, cover); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or StickEditException)
                    {
                        // The game is on the stick: only its cover failed, and the text says how to try again.
                        coverFailed++;
                    }
                }
                if (missing.Count == 0) return;
                try { automatic = await _backend.AutoCoversAsync(t.Root, missing, ct); }
                catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or InvalidOperationException
                                              or StickEditException or HttpRequestException)
                {
                    // A cover never undoes a written game: the text says how to try again.
                    automatic = new SnesCoverReport(0, 0, missing.Count);
                }
            }
        });
        foreach (var row in chosen.Take(written))   // the choices of the others stay for the next try
        {
            row.Selected = false;
            if (!simple) row.CoverPath = null;   // the simple mode has no cover: the choice was not used
        }
    }

    /// <summary>What the automatic covers of the game just written are looked for by.</summary>
    private static SnesCoverRequest CoverRequest(SnesRow row, SnesInstalled game) =>
        new(game.ElfName, row.Rom.EntryInZip ?? row.Rom.FileName, TitleWithoutSuffix(row.Title), row.Rom.HeaderTitle);

    /// <summary>How many covers of the base went in, how many games it does not have and, when the internet failed, how to try again.</summary>
    private static string? AutoCoversText(SnesCoverReport report)
    {
        var parts = new List<string>();
        if (report.Put > 0) parts.Add(string.Format(Format.Culture, Strings.Snes_AutoCovers, report.Put));
        if (report.NotFound > 0) parts.Add(string.Format(Format.Culture, Strings.Snes_AutoCoversNotFound, report.NotFound));
        if (report.Failed > 0) parts.Add(string.Format(Format.Culture, Strings.Snes_AutoCoversRetry, report.Failed));
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    // ---- the games on the stick

    private bool CanDownloadCovers() => CanUseDrive() && OnStick.Any(r => !r.Game.HasCover);

    /// <summary>"Baixar capas que faltam": the cover of each game on the stick without one, from the base of covers of other consoles.</summary>
    [RelayCommand(CanExecute = nameof(CanDownloadCovers))]
    private async Task DownloadCoversAsync()
    {
        if (_host.Target is not { } t) return;
        var missing = OnStick.Where(r => !r.Game.HasCover)
            .Select(r => new SnesCoverRequest(r.Game.ElfName, r.Game.RomFileName, r.Game.Title, RomOnStick: r.Game.RomPath)).ToList();
        if (missing.Count == 0)
        {
            _host.Say(Strings.Snes_NoMissingCovers);
            return;
        }
        await _host.RunWriteAsync(Strings.Progress_SnesAutoCovers, true, async (_, ct) =>
            AutoCoversText(await _backend.AutoCoversAsync(t.Root, missing, ct)) ?? Strings.Snes_NoMissingCovers);
    }

    private bool CanUseStickGame() => CanUseDrive() && SelectedStickGame is not null;

    [RelayCommand(CanExecute = nameof(CanUseStickGame))]
    private async Task RemoveAsync()
    {
        if (_host.Target is not { } t || SelectedStickGame is not { } row) return;
        var question = string.Format(Format.Culture, Strings.Snes_RemoveQuestion, row.Title, row.FileName);
        if (!_dialogs.ConfirmDanger(question, Strings.Snes_RemoveButton)) return;
        await _host.RunWriteAsync(Strings.Progress_AppsRemoving, false, async (_, ct) =>
        {
            var copies = await _backend.RemoveAsync(t.Root, row.Game, ct);
            return copies.Count == 0
                ? string.Format(Format.Culture, Strings.Snes_Removed, row.Title)
                : string.Format(Format.Culture, Strings.Snes_RemovedWithSaves, row.Title, copies.Count);
        });
    }

    [RelayCommand(CanExecute = nameof(CanUseStickGame))]
    private async Task StickCoverAsync()
    {
        if (_host.Target is not { } t || SelectedStickGame is not { } row) return;
        var image = _dialogs.PickImage();
        if (image is null) return;
        await _host.RunWriteAsync(Strings.Progress_SnesCover, false, async (_, _) =>
        {
            await _backend.InstallCoverAsync(t.Root, row.Game.ElfName, image);
            return string.Format(Format.Culture, Strings.Snes_CoverWritten, row.Title);
        });
    }

    [RelayCommand(CanExecute = nameof(CanBackup))]
    private async Task BackupSavesAsync()
    {
        if (_host.Target is not { } t) return;
        var games = OnStick.Select(r => r.Game).ToList();
        // Only reads the stick: the copies go to the program's own folder.
        await _host.RunWriteAsync(Strings.Progress_SnesSaves, false, async (_, _) =>
        {
            var copies = await Task.Run(() => _backend.BackupSaves(t.Root, games));
            return copies.Count == 0 ? Strings.Snes_NoSaves : string.Format(Format.Culture, Strings.Snes_SavesCopied, copies.Count);
        });
    }

    private bool CanBackup() => CanUseDrive() && OnStick.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUseStickGame))]
    private async Task RestoreSaveAsync()
    {
        if (_host.Target is not { } t || SelectedStickGame is not { } row) return;
        var file = _dialogs.PickFile(Strings.Snes_PickSaveTitle, Strings.Snes_SaveFilter);
        if (file is null) return;
        var question = string.Format(Format.Culture, Strings.Snes_RestoreQuestion, row.Title, Path.GetFileName(file));
        if (!_dialogs.ConfirmDanger(question, Strings.Snes_RestoreButton)) return;
        await _host.RunWriteAsync(Strings.Progress_SnesSaves, false, async (_, _) =>
        {
            var kept = await Task.Run(() => _backend.RestoreSave(t.Root, row.Game, file));
            return kept is null
                ? string.Format(Format.Culture, Strings.Snes_SaveRestored, row.Title)
                : string.Format(Format.Culture, Strings.Snes_SaveRestoredKept, row.Title, Path.GetFileName(kept));
        });
    }

    [RelayCommand]
    private void OpenSavesFolder() => _dialogs.OpenFolder(_backend.SavesFolder);

    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task SaveConfigAsync()
    {
        if (_host.Target is not { } t) return;
        var config = _config ?? Snes9xConfig.Read(t.Root);
        config.VideoMode = VideoMode;
        config.Filter = Filter;
        config.Frameskip = FrameskipIndex - 1;
        config.Sound = Sound;
        config.Renderer = Renderer;
        await _host.RunWriteAsync(Strings.Progress_SnesConfig, false, async (_, _) =>
        {
            await Task.Run(() => _backend.WriteConfig(t.Root, config));
            return Strings.Snes_ConfigWritten;
        });
    }

    // ---- why a button is off

    public string DriveDisabledReason => !_host.HasDrive ? Strings.Reason_NoDrive : !_host.IsIdle ? Strings.Reason_Busy : "";

    public string WriteDisabledReason => DriveDisabledReason is { Length: > 0 } drive ? drive : IsDownloading ? Strings.Reason_SnesDownloading
        : Chosen.Count == 0 ? Strings.Reason_SnesChoose : "";

    public string RowDisabledReason =>
        !_host.IsIdle ? Strings.Reason_Busy : SelectedRom is null ? Strings.Reason_SnesChooseRom : SelectedRom.Problem ?? "";

    public string ItemDisabledReason => RowDisabledReason is { Length: > 0 } row ? row : SimpleMode ? Strings.Reason_SnesSimpleMode : "";

    public string PatchDisabledReason => RowDisabledReason is { Length: > 0 } row ? row : IsDownloading ? Strings.Reason_SnesDownloading : "";

    public string TranslateDisabledReason => PatchDisabledReason is { Length: > 0 } row ? row
        : SelectedRom?.SelectedOffer is not { } offer ? Strings.Reason_SnesNoTranslation : !offer.CanDownload ? Strings.Reason_SnesOnlySite : "";

    public string OpenSiteDisabledReason => SelectedRom is null ? Strings.Reason_SnesChooseRom
        : SelectedRom.SelectedOffer is not { } offer ? Strings.Reason_SnesNoTranslation : offer.Translation.Page is null ? Strings.Reason_SnesNoPage : "";

    public string CreditsDisabledReason => SelectedRom is null ? Strings.Reason_SnesChooseRom
        : SelectedRom.SelectedOffer is null ? Strings.Reason_SnesNoTranslation : "";

    public string CoversDisabledReason => DriveDisabledReason is { Length: > 0 } drive ? drive
        : OnStick.Count == 0 ? Strings.Snes_StickEmpty : OnStick.All(r => r.Game.HasCover) ? Strings.Reason_SnesNoMissingCover : "";

    public string StickDisabledReason => DriveDisabledReason is { Length: > 0 } drive ? drive : SelectedStickGame is null ? Strings.Reason_SnesChooseGame : "";
}
