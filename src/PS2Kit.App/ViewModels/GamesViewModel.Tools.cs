using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Redump;
using PS2Kit.Core.Zso;

namespace PS2Kit.App.ViewModels;

/// <summary>What the "Mostrar:" box of the game list lets through.</summary>
public enum GameFilter { All, NoCover, NoDisc, NoCoverOrDisc, WithCover }

/// <summary>One line of the "Mostrar:" box (a class, not a tuple: the XAML paths <c>Value</c> and <c>Text</c> need properties).</summary>
public sealed record FilterChoice(GameFilter Value, string Text);

/// <summary>The tools of the "No pendrive" list: filter, statistics line, list export and PS1 renaming.</summary>
public sealed partial class GamesViewModel
{
    /// <summary>The choices of the "Mostrar:" box.</summary>
    public IReadOnlyList<FilterChoice> FilterChoices { get; } =
    [
        new(GameFilter.All, Strings.Filter_All),
        new(GameFilter.NoCover, Strings.Filter_NoCover),
        new(GameFilter.NoDisc, Strings.Filter_NoDisc),
        new(GameFilter.NoCoverOrDisc, Strings.Filter_NoCoverOrDisc),
        new(GameFilter.WithCover, Strings.Filter_WithCover),
    ];

    /// <summary>PS1 games have no disc image in OPL, so they never count as "sem disco".</summary>
    private static bool Passes(InstalledGameViewModel g, GameFilter filter) => filter switch
    {
        GameFilter.NoCover => !g.HasCover,
        GameFilter.NoDisc => !g.IsPs1 && !g.HasDisc,
        GameFilter.NoCoverOrDisc => !g.HasCover || (!g.IsPs1 && !g.HasDisc),
        GameFilter.WithCover => g.HasCover,
        _ => true,
    };

    /// <summary>The summary under the list (of every game on the drive, not only the shown ones); null without games.</summary>
    [ObservableProperty] public partial string? StatsLine { get; private set; }

    private void UpdateStats()
    {
        StatsLine = StickStats.Line(Installed.Select(g => g.Model).ToList());
        ExportListCommand.NotifyCanExecuteChanged();
    }

    private bool CanExportList() => Installed.Count > 0 && !IsPanelBusy;

    /// <summary>"Exportar lista...": every game of the drive (the filter does not apply) as a CSV file.</summary>
    [RelayCommand(CanExecute = nameof(CanExportList))]
    private void ExportList()
    {
        if (!CanExportList()) return;
        var path = _dialogs.PickSaveFile(Strings.Export_Title, Strings.Export_FileName, Strings.Export_Filter);
        if (path is null) return;
        try
        {
            _backend.SaveList(path, Installed.Select(g => g.Model).ToList());
            SetStatus(string.Format(Format.Culture, Strings.Export_Done, path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            SetStatus(ErrorReporter.Banner(e, Strings.Export_Failed), isError: true);
        }
    }

    /// <summary>Renames a PS1 game: the title of its title.cfg (what OPL shows); the files keep their names.</summary>
    private async Task RenamePs1Async(DriveTarget t, InstalledGame game)
    {
        var vm = RenameViewModel.ForPs1(game);
        if (!_dialogs.AskRename(vm) || !vm.CanAccept) return;
        if (!SameRoot(Target, t)) return; // the drive changed while the window was open
        if (!CanRename()) { SetStatus(BusyMessage, isError: true); return; }

        var title = vm.FinalName;
        string? error = null;
        bool reread;
        IsPanelBusy = true;
        try
        {
            try
            {
                await UseDriveAsync(() => { _backend.RenamePs1(t.Root, game, title); return true; });
            }
            catch (StickEditException e) { error = ErrorReporter.DoText(e); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = ErrorReporter.Banner(e, Strings.Games_RenameFailed); }
            reread = await RescanAsync(StickExam.KeyOf(game));
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (error is not null) SetStatusAfter(reread, error, isError: true);
        else SetStatusAfter(reread, Strings.Games_Renamed);
    }

    // ---- Conferir cópia

    /// <summary>A game of the list that is not PS1 (there is no MD5 check for PS1).</summary>
    private bool CanHash() => CanUseDrive() && Selected is { IsPs1: false };

    /// <summary>
    /// "Conferir cópia…": the MD5 of the selected game on the stick, compared with the same game in the library.
    /// The window is modal; the calculation runs while it is open.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanHash))]
    private async Task HashAsync()
    {
        if (Target is not { } t || Selected is not { IsPs1: false } row) return;
        var game = row.Model;
        var vm = new HashViewModel(row.Title);
        var sums = new RedumpSums();
        vm.DownloadListAction = () => DownloadRedumpListAsync(vm, sums);
        vm.ChooseListAction = () => ChooseRedumpListAsync(vm, sums);
        IsPanelBusy = true;
        try
        {
            var run = RunHashAsync(vm, t.Root, game, sums);
            _dialogs.ShowHash(vm);
            vm.CancelCommand.Execute(null); // the window was closed while it ran: stop reading
            await run;
        }
        finally
        {
            vm.Release();
            IsPanelBusy = false;
        }
    }

    /// <summary>Where the person downloads the Redump list. The program only opens the page; it never downloads from it.</summary>

    /// <summary>Opens an address in the browser (<see cref="Services.IShellService.OpenPage"/> in the program); null: the button does nothing.</summary>
    public Action<string>? OpenPage { get; set; }

    /// <summary>What "Conferir cópia" learned, kept so a list chosen afterwards compares without reading the game again.</summary>
    private sealed class RedumpSums
    {
        public string? Stick;
        public string? Library;
        public long ImageBytes;
    }

    /// <summary>Fills <paramref name="vm"/>; never throws (everything ends as the text of the window).</summary>
    private async Task RunHashAsync(HashViewModel vm, string root, InstalledGame game, RedumpSums sums)
    {
        var ct = vm.Token;
        vm.IsRunning = true;
        vm.StageText = Strings.Hash_StagePen;
        try
        {
            vm.Md5 = await _backend.HashAsync(root, game, new Progress<double>(p => vm.Progress = p * 100), ct);
            vm.Progress = 100;
            sums.ImageBytes = _backend.ImageBytes(root, game);
            sums.Stick = vm.Md5;

            // The library is a second opinion: whatever goes wrong there is said, and the Redump list still gets the
            // stick's MD5 below. Only a cancellation stops everything.
            try
            {
                await CompareWithLibraryAsync(vm, root, game, sums, ct);
            }
            catch (StickEditException e) { vm.ResultText = ErrorReporter.DoText(e); }
            catch (Exception e) when (e is not OperationCanceledException) { vm.ResultText = ErrorReporter.Banner(e, Strings.Hash_LibraryReadFailed); }
            await ShowSavedRedumpAsync(vm, sums, ct);
        }
        catch (OperationCanceledException) { vm.ResultText = Strings.Hash_Cancelled; vm.RedumpText = ""; }
        catch (StickEditException e) { vm.ResultText = ErrorReporter.DoText(e); }
        catch (InvalidZsoException e) { vm.ResultText = ErrorReporter.DoText(e); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { vm.ResultText = ErrorReporter.Banner(e, Strings.Hash_ReadFailed); }
        catch (Exception e) { vm.ResultText = ErrorReporter.Banner(e, Strings.Hash_LibraryReadFailed); } // never escapes; recorded
        finally
        {
            vm.StageText = "";
            vm.IsRunning = false;
        }
    }

    /// <summary>The library copy of the same game: its MD5 against the stick's, or "not in the library".</summary>
    private async Task CompareWithLibraryAsync(HashViewModel vm, string root, InstalledGame game, RedumpSums sums, CancellationToken ct)
    {
        string? libraryPath = null;
        if (game.Code is not null)
        {
            vm.StageText = Strings.Hash_StageLibrary;
            vm.Progress = 0;
            libraryPath = await _backend.FindInLibraryAsync(root, game, ct);
        }
        if (libraryPath is null) { vm.ResultText = Strings.Hash_NotInLibrary; return; }
        var libraryMd5 = await _backend.HashFileAsync(libraryPath, new Progress<double>(p => vm.Progress = p * 100), ct);
        sums.Library = libraryMd5;
        vm.ResultText = string.Equals(vm.Md5, libraryMd5, StringComparison.OrdinalIgnoreCase)
            ? Strings.Hash_Identical
            : Strings.Hash_Different;
    }

    /// <summary>The list chosen before, if any; a kept list that no longer reads says to choose it again (the MD5 result stays).</summary>
    private async Task ShowSavedRedumpAsync(HashViewModel vm, RedumpSums sums, CancellationToken ct)
    {
        RedumpList? list;
        try
        {
            list = await _backend.LoadRedumpAsync(ct);
        }
        catch (RedumpListException e) { vm.HasRedumpList = false; vm.RedumpListText = ""; vm.RedumpText = ErrorReporter.DoText(e); return; }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never takes the MD5 result with it: only the Redump part says the kept list must be chosen again.
            vm.HasRedumpList = false;
            vm.RedumpListText = "";
            vm.RedumpText = ErrorReporter.Banner(e, Strings.Hash_RedumpSavedUnreadable);
            return;
        }
        ShowRedump(vm, list, sums);
    }

    /// <summary>"Baixar a lista": from libretro-database; it is checked, kept and compared at once. The old list, if any, stays when it fails.</summary>
    private async Task DownloadRedumpListAsync(HashViewModel vm, RedumpSums sums)
    {
        vm.RedumpText = string.Format(Format.Culture, Strings.Lists_Downloading, RomListKind.Ps2.DisplayName);
        try
        {
            var list = await _backend.DownloadRedumpAsync(vm.Token);
            ShowRedump(vm, list, sums);
        }
        catch (OperationCanceledException) when (vm.Token.IsCancellationRequested) { } // the window was closed
        catch (RedumpListException e) { vm.RedumpText = ErrorReporter.DoText(e); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            vm.RedumpText = ErrorReporter.Banner(e, Strings.Lists_DownloadFailed);
        }
    }

    /// <summary>"Escolher a lista…": the person picks a list file they already have; it is checked, kept and compared at once.</summary>
    private async Task ChooseRedumpListAsync(HashViewModel vm, RedumpSums sums)
    {
        if (_dialogs.PickFile(Strings.Hash_RedumpChooseTitle, Strings.Hash_RedumpFilter) is not { } path) return;
        try
        {
            var list = await _backend.ImportRedumpAsync(path, vm.Token);
            ShowRedump(vm, list, sums);
        }
        catch (OperationCanceledException) { } // the window was closed
        catch (RedumpListException e) { vm.RedumpText = ErrorReporter.DoText(e); } // the old list, if any, stays
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { vm.RedumpText = ErrorReporter.Banner(e, Strings.Hash_RedumpImportFailed); }
    }

    /// <summary>
    /// What the list says. When the library copy has another MD5, both are looked up and each line says which copy it is about;
    /// a "different" verdict is explained as normal for a translated or changed game, and a CD is never compared.
    /// </summary>
    private static void ShowRedump(HashViewModel vm, RedumpList? list, RedumpSums sums)
    {
        vm.HasRedumpList = list is not null;
        if (list is null)
        {
            vm.RedumpListText = "";
            vm.RedumpText = Strings.Hash_RedumpNoList;
            return;
        }
        vm.RedumpListText = list.Version.Length > 0
            ? string.Format(Format.Culture, Strings.Hash_RedumpListInfo, list.Version, list.Games.ToString("N0", Format.Culture))
            : string.Format(Format.Culture, Strings.Hash_RedumpListInfoNoDate, list.Games.ToString("N0", Format.Culture));
        if (sums.Stick is null) { vm.RedumpText = ""; return; } // the game was not read (cancelled or refused)

        var stick = Verdict(list.Find(sums.Stick, sums.ImageBytes));
        if (sums.Library is null || string.Equals(sums.Library, sums.Stick, StringComparison.OrdinalIgnoreCase))
        {
            vm.RedumpText = string.Format(Format.Culture, Strings.Hash_RedumpSaid, stick);
            return;
        }
        var library = Verdict(list.Find(sums.Library, sums.ImageBytes));
        vm.RedumpText = string.Format(Format.Culture, Strings.Hash_RedumpSaidStick, stick) + Environment.NewLine
                      + string.Format(Format.Culture, Strings.Hash_RedumpSaidLibrary, library);
    }

    private static string Verdict(RedumpAnswer answer) => answer.Verdict switch
    {
        RedumpVerdict.Known => string.Format(Format.Culture, Strings.Hash_RedumpKnown, string.Join("; ", answer.Names)),
        RedumpVerdict.NotComparable => Strings.Hash_RedumpCd,
        _ => Strings.Hash_RedumpDifferent,
    };

    // ---- Configurar jogo

    /// <summary>
    /// A PS2 game with a code (the OPL keeps its settings in <c>CFG/&lt;code&gt;.cfg</c>), or any PS1 game (POPStarter reads
    /// the <c>CHEATS.TXT</c> of each disc's folder, code or not).
    /// </summary>
    private bool CanConfigure() => CanUseDrive() && Selected is { } s && (s.IsPs1 ? !IsNetworkLibrary : s.Model.Code is not null);

    /// <summary>Why "Configurar…" is off for the selected PS2 game (it has no code); null otherwise.</summary>
    public string? ConfigureHint => Selected is { IsPs1: false, Model.Code: null } ? Strings.Config_NoCode : null;

    /// <summary>What "Configurar…" changes: the OPL's settings for a PS2 game, the POPStarter's file for a PS1 game.</summary>
    public string ConfigureTip => Selected is { IsPs1: true } ? Strings.Ps1Cfg_ButtonTip : Strings.Config_ButtonTip;

    /// <summary>
    /// "Configurar…": reads the settings of the selected game, shows the window and writes what it answers (or removes the
    /// file, after asking). The window is modal; nothing is written if the drive changed while it was open.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanConfigure))]
    private async Task ConfigureAsync()
    {
        if (Target is { } t1 && Selected is { IsPs1: true } ps1)
        {
            await ConfigurePs1Async(t1, ps1);
            return;
        }
        if (Target is not { } t || Selected is not { IsPs1: false } row || row.Model.Code is not { } code) return;

        GameConfigData data;
        try
        {
            data = await ReadDriveAsync(() => _backend.LoadConfig(t.Root, code));
        }
        catch (StickEditException e) { SetStatus(ErrorReporter.DoText(e), isError: true); return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetStatus(ErrorReporter.Banner(e, Strings.Config_LoadFailed), isError: true); return; }
        if (!SameRoot(Target, t) || !CanConfigure()) return; // things changed while it read

        var vm = new GameConfigViewModel(row.Title, code, data, t.FileSystem == TargetFileSystem.ExFat,
            (name, sizeMb) => CreateVmcAsync(t, name, sizeMb));
        if (!_dialogs.ShowGameConfig(vm))
        {
            // "Editar cheats…" closes the window like Cancelar and goes on to the cheat editor of the same game.
            if (vm.OpenCheatsRequested && SameRoot(Target, t) && CanCheats()) await EditCheatsAsync(t, row, code);
            return;
        }
        if (!SameRoot(Target, t)) return; // the drive changed while the window was open
        if (!CanConfigure()) { SetStatus(BusyMessage, isError: true); return; }

        var remove = vm.RemoveRequested;
        if (remove && !_dialogs.Confirm(Strings.Config_RemoveConfirm)) return;
        if (!SameRoot(Target, t)) return; // the drive changed while the question was open

        var settings = vm.Result;
        string? error = null;
        bool reread;
        IsPanelBusy = true;
        try
        {
            try
            {
                await UseDriveAsync(() =>
                {
                    if (remove) _backend.RemoveConfig(t.Root, code);
                    else _backend.SaveConfig(t.Root, code, settings);
                    return true;
                });
            }
            catch (StickEditException e) { error = ErrorReporter.DoText(e); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = ErrorReporter.Banner(e, Strings.Config_SaveFailed); }
            reread = await RescanAsync(StickExam.KeyOf(row.Model));
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (error is not null) SetStatusAfter(reread, error, isError: true);
        else SetStatusAfter(reread, remove ? Strings.Config_Removed : Strings.Config_Saved);
    }

    /// <summary>
    /// "Configurar…" of a PS1 game: reads its <c>CHEATS.TXT</c>, shows the window and writes what it answers in the folder
    /// of every disc. Nothing is written when nothing changed (even when the discs differ), nor when
    /// the drive changed while the window was open.
    /// </summary>
    private async Task ConfigurePs1Async(DriveTarget t, InstalledGameViewModel row)
    {
        Ps1Config config;
        try
        {
            config = await ReadDriveAsync(() => _backend.LoadPs1Config(t.Root, row.Model));
        }
        catch (StickEditException e) { SetStatus(ErrorReporter.DoText(e), isError: true); return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetStatus(ErrorReporter.Banner(e, Strings.Config_LoadFailed), isError: true); return; }
        if (!SameRoot(Target, t) || !CanConfigure()) return; // things changed while it read

        var vm = new Ps1ConfigViewModel(row.Title, config);
        if (!_dialogs.ShowPs1Config(vm)) return;
        if (!SameRoot(Target, t)) return; // the drive changed while the window was open
        if (!CanConfigure()) { SetStatus(BusyMessage, isError: true); return; }

        var settings = vm.Result;
        if (settings == config.Settings) return; // nothing to write, even when the discs differ
        var removed = Ps1CheatsFile.Build(settings).Length == 0 && !config.LinesDiffer;
        string? error = null;
        bool reread;
        IsPanelBusy = true;
        try
        {
            try
            {
                await UseDriveAsync(() => { _backend.SavePs1Config(t.Root, row.Model, settings); return true; });
            }
            catch (StickEditException e) { error = ErrorReporter.DoText(e); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = ErrorReporter.Banner(e, Strings.Config_SaveFailed); }
            reread = await RescanAsync(StickExam.KeyOf(row.Model));
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (error is not null) SetStatusAfter(reread, error, isError: true);
        else SetStatusAfter(reread, removed ? Strings.Ps1Cfg_Removed : Strings.Ps1Cfg_Saved);
    }

    /// <summary>Creates a memory card for the open window; refuses (nothing written) when the drive is no longer the one it was opened on.</summary>
    private async Task<VmcEntry> CreateVmcAsync(DriveTarget t, string name, int sizeMb)
    {
        if (!SameRoot(Target, t)) throw new StickEditException(StickGameEdits.StickMissingText);
        return await UseDriveAsync(() => _backend.CreateVmcAsync(t.Root, name, sizeMb, CancellationToken.None));
    }

    // ---- Cheats

    /// <summary>
    /// A PS2 game with a code (the OPL keeps cheats in <c>CHT/&lt;code&gt;.cht</c>). Not <see cref="CanConfigure"/>, which
    /// also takes PS1 games: their codes go in the free field of their own "Configurar…" window.
    /// </summary>
    private bool CanCheats() => CanUseDrive() && Selected is { IsPs1: false, Model.Code: not null };

    /// <summary>Why "Cheats…" is off for the selected game (a PS1 game, or a PS2 game without a code); null otherwise.</summary>
    public string? CheatsHint => Selected switch
    {
        { IsPs1: true } => Strings.Reason_CheatsPs1,
        { Model.Code: null } => Strings.Cheats_NoCode,
        _ => null,
    };

    /// <summary>"Cheats…": opens the cheat editor of the selected game and writes the list it answers.</summary>
    [RelayCommand(CanExecute = nameof(CanCheats))]
    private async Task CheatsAsync()
    {
        if (Target is not { } t || Selected is not { IsPs1: false } row || row.Model.Code is not { } code) return;
        await EditCheatsAsync(t, row, code);
    }

    /// <summary>
    /// Reads the cheats and the settings of the game, shows the editor and writes what it answers. A list that is not empty
    /// offers to turn the cheats on in the game's settings; an empty one asks before deleting the file. Nothing is written
    /// if the drive changed while the window was open.
    /// </summary>
    private async Task EditCheatsAsync(DriveTarget t, InstalledGameViewModel row, GameCode code)
    {
        CheatParse current;
        GameConfigData data;
        try
        {
            (current, data) = await ReadDriveAsync(() => (_backend.LoadCheats(t.Root, code), _backend.LoadConfig(t.Root, code)));
        }
        catch (StickEditException e) { SetStatus(ErrorReporter.DoText(e), isError: true); return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetStatus(ErrorReporter.Banner(e, Strings.Config_LoadFailed), isError: true); return; }
        if (!SameRoot(Target, t) || !CanCheats()) return; // things changed while it read

        Task<WideCheatAnswer>? search = null;
        var vm = new CheatEditorViewModel(row.Title, code, current,
            () => _dialogs.PickFile(Strings.Cheats_PickTitle, Strings.Cheats_PickFilter),
            CheatEditorViewModel.ReadCheatFile, _dialogs.Confirm,
            _backend.HasWideCheats ? ct => search = UseDriveAsync(() => _backend.FindWideCheatAsync(row.Model, ct)) : null,
            _backend.WideCheatSource, data.Settings is { Cheats: Choice3.On, CheatsChoose: false });
        bool save;
        try { save = _dialogs.ShowCheatEditor(vm); }
        finally { vm.Release(); }
        if (!save) return;
        if (search is not null)
        {
            // Still letting go of the drive: without this wait, Salvar would be refused as "busy". Its result is nobody's anymore.
            try { await search; }
            catch (Exception) { }
        }
        if (!SameRoot(Target, t)) return; // the drive changed while the window was open
        if (!CanCheats()) { SetStatus(BusyMessage, isError: true); return; }

        var list = vm.Result;
        var remove = list.Count == 0;
        if (remove)
        {
            if (!row.Model.HasCheats) return; // no file and no cheats: nothing to do
            if (!_dialogs.Confirm(Strings.Cheats_AskDelete)) return;
        }
        var enable = !remove && data.Settings.Cheats != Choice3.On && _dialogs.Confirm(Strings.Cheats_AskEnable);
        if (!SameRoot(Target, t)) return; // the drive changed while the questions were open

        string? error = null;
        var enabled = false;
        bool reread;
        IsPanelBusy = true;
        try
        {
            try
            {
                await UseDriveAsync(() => { _backend.SaveCheats(t.Root, code, row.Title, list); return true; });
            }
            catch (StickEditException e) { error = ErrorReporter.DoText(e); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = ErrorReporter.Banner(e, Strings.Config_SaveFailed); }

            if (error is null && enable)
            {
                try
                {
                    // The settings are read again: anything saved meanwhile stays; only the cheat keys change.
                    await UseDriveAsync(() =>
                    {
                        var fresh = _backend.LoadConfig(t.Root, code).Settings;
                        _backend.SaveConfig(t.Root, code, fresh with { Cheats = Choice3.On, CheatsChoose = true });
                        return true;
                    });
                    enabled = true;
                }
                catch (StickEditException e) { error = string.Format(Format.Culture, Strings.Cheats_EnableFailed, ErrorReporter.DoText(e)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    error = string.Format(Format.Culture, Strings.Cheats_EnableFailed, ErrorReporter.Banner(e, Strings.Config_SaveFailed));
                }
            }
            reread = await RescanAsync(StickExam.KeyOf(row.Model));
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (error is not null) SetStatusAfter(reread, error, isError: true);
        else SetStatusAfter(reread, remove ? Strings.Cheats_Removed : enabled ? Strings.Cheats_SavedEnabled : Strings.Cheats_Saved);
    }

    // ---- Configurações antigas

    private IReadOnlyList<GameCode> _oldConfigs = [];

    /// <summary>"N jogos têm configuração de OPL antigo." when the last reading found some; null otherwise.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpgradeConfigsCommand))]
    public partial string? OldConfigsLine { get; private set; }

    private void SetOldConfigs(IReadOnlyList<GameCode> codes)
    {
        _oldConfigs = codes;
        OldConfigsLine = codes.Count switch
        {
            0 => null,
            1 => Strings.OldCfg_LineOne,
            var n => string.Format(Format.Culture, Strings.OldCfg_LineMany, n),
        };
    }

    /// <summary>
    /// Looks for settings files of an old OPL after a reading of the stick. A reading error is ignored (no line, no message):
    /// the line is only a convenience. Skipped while ISOs are being read to be added.
    /// </summary>
    private async Task RefreshOldConfigsAsync(DriveTarget target)
    {
        if (IsPreparing) return;
        IReadOnlyList<GameCode> found;
        try
        {
            found = await ReadDriveAsync(() => _backend.FindOldConfigs(target.Root));
        }
        catch (Exception e) when (e is StickEditException or IOException or UnauthorizedAccessException)
        {
            found = [];
        }
        if (!SameRoot(Target, target)) return; // drive changed meanwhile
        SetOldConfigs(found);
    }

    private bool CanUpgradeConfigs() => CanUseDrive() && _oldConfigs.Count > 0;

    /// <summary>"Atualizar" on the old-configuration line: shows the games, asks, converts them all and rereads.</summary>
    [RelayCommand(CanExecute = nameof(CanUpgradeConfigs))]
    private async Task UpgradeConfigsAsync()
    {
        if (Target is not { } t) return;
        var codes = _oldConfigs.ToList();
        var lines = codes.Select(c =>
        {
            var game = Installed.FirstOrDefault(g => g.Model.Code is { } gc && string.Equals(gc.Value, c.Value, StringComparison.OrdinalIgnoreCase));
            return game is null ? c.Value : $"{game.Title} ({c.Value})";
        }).ToList();
        var nl = Environment.NewLine;
        var question = Strings.OldCfg_Ask + nl + nl + string.Join(nl, ReportLines.Capped(lines)) + nl + nl + Strings.OldCfg_AskEnd;
        if (!_dialogs.Confirm(question)) return;
        if (!SameRoot(Target, t)) return; // the drive changed while the question was open
        if (!CanUpgradeConfigs()) { SetStatus(BusyMessage, isError: true); return; }

        string? error = null;
        var changed = 0;
        bool reread;
        IsPanelBusy = true;
        try
        {
            try
            {
                changed = await UseDriveAsync(() => _backend.UpgradeConfigs(t.Root, codes));
            }
            catch (StickEditException e) { error = ErrorReporter.DoText(e); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = ErrorReporter.Banner(e, Strings.Config_SaveFailed); }
            reread = await RescanAsync();
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (error is not null) SetStatusAfter(reread, error, isError: true);
        else SetStatusAfter(reread, changed switch
        {
            0 => Strings.OldCfg_None,
            1 => Strings.OldCfg_DoneOne,
            var n => string.Format(Format.Culture, Strings.OldCfg_DoneMany, n),
        });
    }

    // ---- Converter ISO <-> ZSO

    /// <summary>"Converter ISO ↔ ZSO…" is running (shows its progress and Cancelar).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConvertCancelCommand))]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    public partial bool IsConverting { get; private set; }

    private CancellationTokenSource? _convertCts;

    /// <summary>A PS2 game: a whole one in CD/ or DVD/ (ISO ↔ ZSO), or a split one, which goes back to ISO. Not PS1.</summary>
    private bool CanConvert() => CanUseDrive() && !IsNetworkLibrary && Selected is { IsPs1: false, Model.Storage: GameStorage.IsoCd or GameStorage.IsoDvd or GameStorage.Ul };

    private bool SelectedIsSplit => Selected is { Model.Storage: GameStorage.Ul };

    /// <summary>"Converter ISO ↔ ZSO…", or "Voltar para ISO…" when the chosen game is split (one button that changes its name).</summary>
    public string ConvertButtonText => SelectedIsSplit ? Strings.Games_ConvertUl : Strings.Games_Convert;

    public string ConvertButtonTip => SelectedIsSplit ? Strings.Games_ConvertUlTip : Strings.Games_ConvertTip;

    /// <summary>The games "Converter vários…" offers: whole PS2 games.</summary>
    private static bool IsWholeGame(InstalledGameViewModel g) =>
        g is { IsPs1: false, Model.Storage: GameStorage.IsoCd or GameStorage.IsoDvd };

    private bool CanConvertMany() => CanUseDrive() && !IsNetworkLibrary && Installed.Any(IsWholeGame);

    /// <summary>"Converter vários…": reads what each game needs, opens the choice window and converts the checked ones.</summary>
    [RelayCommand(CanExecute = nameof(CanConvertMany))]
    private async Task ConvertManyAsync()
    {
        if (Target is not { } t) return;
        var target = RefreshTarget() ?? t;
        var games = Installed.Where(IsWholeGame).ToList();
        if (await ReadForConvertAsync(t, () => games.Select(g => (Game: g, Plan: _backend.PlanConversion(target, g.Model))).ToList()) is not { } plans) return;

        var window = new ConvertManyViewModel(plans, target.FreeBytes);
        if (!_dialogs.PickConversions(window)) return;
        var chosen = window.Chosen.Select(r => r.Game).ToList();
        if (chosen.Count > 0) await RunConversionAsync(t, target, chosen, fullReport: true);
    }

    /// <summary>
    /// The look at the stick before asking. Null when it could not be read (already said on the screen: pulled out right now, it
    /// is a line like any other reading, not the error window) or when the drive changed meanwhile.
    /// </summary>
    private async Task<List<T>?> ReadForConvertAsync<T>(DriveTarget t, Func<List<T>> read)
    {
        try
        {
            var result = await UseDriveAsync(read);
            return SameRoot(Target, t) ? result : null;
        }
        catch (StickEditException e) { SetStatus(ErrorReporter.DoText(e), isError: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus(ErrorReporter.Banner(e, Strings.Games_ScanFailed), isError: true);
        }
        return null;
    }

    /// <summary>"Converter ISO ↔ ZSO…": converts the selected game (the list has single selection).</summary>
    [RelayCommand(CanExecute = nameof(CanConvert))]
    private Task ConvertAsync() => Selected is { } row ? ConvertGamesAsync([row]) : Task.CompletedTask;

    private bool CanCancelConvert() => IsConverting;

    /// <summary>Stops the game being converted (its original stays) and the ones after it.</summary>
    [RelayCommand(CanExecute = nameof(CanCancelConvert))]
    private void ConvertCancel() => _convertCts?.Cancel();

    // The window is closing: the conversion ends without its summary window.
    private bool _closingDuringConvert;

    /// <summary>
    /// Cancels the conversion and waits until it has really stopped (the partial file removed, the original kept, the drive
    /// reread). Used when the window closes in the middle of a conversion.
    /// </summary>
    public async Task CancelConvertAndWaitAsync()
    {
        if (!IsConverting) return;
        // Continuations run later, not inside the conversion's own "finally".
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IsConverting) && !IsConverting) stopped.TrySetResult();
        }
        PropertyChanged += OnChanged;
        try
        {
            _closingDuringConvert = true;
            _convertCts?.Cancel();
            if (IsConverting) await stopped.Task;
        }
        finally
        {
            PropertyChanged -= OnChanged;
        }
    }

    // A split game's path is ul.cfg: it goes back to ISO, never to ZSO.
    private static bool GoesToZso(InstalledGame game) =>
        game.Storage != GameStorage.Ul && !Path.GetExtension(game.Path).Equals(".zso", StringComparison.OrdinalIgnoreCase);

    private static string ConvertLine(InstalledGameViewModel r) => string.Format(Format.Culture,
        r.Model.Storage == GameStorage.Ul ? Strings.Convert_LineUlToIso : GoesToZso(r.Model) ? Strings.Convert_LineToZso : Strings.Convert_LineToIso,
        r.Title);

    /// <summary>
    /// Asks (Yes/No) with the list "Name: ISO → ZSO", the OPL 1.2 notice and the refused games with their reason, then converts
    /// one game at a time, rereads the stick and shows a summary. A failure of one game never stops the others.
    /// </summary>
    internal async Task ConvertGamesAsync(IReadOnlyList<InstalledGameViewModel> rows)
    {
        if (Target is not { } t || rows.Count == 0) return;
        if (!CanUseDrive()) { SetStatus(BusyMessage, isError: true); return; }
        var target = RefreshTarget() ?? t;

        if (await ReadForConvertAsync(t, () =>
                rows.Select(r => (Row: r, Why: _backend.WhyCannotConvert(target, r.Model))).ToList()) is not { } checks) return;
        var todo = checks.Where(c => c.Why is null).Select(c => c.Row).ToList();
        var refused = checks.Where(c => c.Why is not null).Select(c => $"{c.Row.Title}: {c.Why}").ToList();

        if (todo.Count == 0)
        {
            _dialogs.ShowError(ReportLines.AsError(Strings.Convert_Refused, Strings.Report_NothingChanged, refused));
            return;
        }

        var nl = Environment.NewLine;
        var question = new List<string> { Strings.Convert_Ask, "" };
        question.AddRange(ReportLines.Capped(todo.Select(ConvertLine).ToList()));
        if (todo.Any(r => GoesToZso(r.Model))) { question.Add(""); question.Add(Strings.Games_ZsoNote); }
        if (todo.Any(r => r.Model.Storage == GameStorage.Ul)) { question.Add(""); question.Add(Strings.Convert_UlNote); }
        if (refused.Count > 0)
        {
            question.Add("");
            question.Add(Strings.Convert_AskRefused);
            question.AddRange(ReportLines.Capped(refused));
        }
        question.Add("");
        question.Add(Strings.Convert_AskEnd);
        if (!_dialogs.Confirm(string.Join(nl, question))) return;
        await RunConversionAsync(t, target, todo, fullReport: false);
    }

    /// <summary>
    /// Converts the games already accepted, one at a time, rereads the stick and shows a summary. A failure of one game never
    /// stops the others.
    /// </summary>
    /// <param name="fullReport">The summary opens even when everything went well, with the space the stick gained.</param>
    private async Task RunConversionAsync(DriveTarget t, DriveTarget target, List<InstalledGameViewModel> todo, bool fullReport)
    {
        if (!SameRoot(Target, t)) return; // the drive changed while the question was open
        if (!CanUseDrive()) { SetStatus(BusyMessage, isError: true); return; }

        using var cts = new CancellationTokenSource();
        _convertCts = cts;
        var ct = cts.Token;
        var converted = 0;
        var problems = new List<string>();
        var notes = new List<string>();
        var retry = new List<InstalledGameViewModel>(); // failed for a reason that may be gone on a second try
        var cancelled = false;
        bool reread;
        IsPanelBusy = true;
        IsConverting = true;
        SetStatus(null);
        var op = BeginOperation(indeterminate: false);
        _meter = new QueueMeter(todo.Select(r => r.Model.SizeBytes).ToList());
        var anyFailed = false;
        try
        {
            // Progress is created here, on the UI thread, so its callbacks update the bound properties like the queue does.
            var progress = new Progress<CopyProgress>(p =>
            {
                ProgressPercent = p.BytesTotal > 0 ? 100.0 * p.BytesDone / p.BytesTotal : 0;
                StageText = p.Stage;
                SpeedText = Format.Speed(p.BytesPerSecond);
                ReportQueue(op, p.BytesTotal > 0 ? (double)p.BytesDone / p.BytesTotal : 0);
                RemainingText = QueueRemainingText;
            });
            for (var i = 0; i < todo.Count; i++)
            {
                if (ct.IsCancellationRequested) { cancelled = true; break; }
                var row = todo[i];
                ProgressText = string.Format(Format.Culture, Strings.Convert_Progress, i + 1, todo.Count, row.Title);
                ProgressPercent = 0;
                StageText = null;
                SpeedText = null;
                _queueIndex = i;
                ReportQueue(op, 0);
                var current = RefreshTarget() ?? target;
                try
                {
                    var result = await UseDriveAsync(() => _backend.ConvertAsync(current, row.Model, progress, ct));
                    converted++;
                    if (result.Warning is { Length: > 0 } w) notes.Add($"{row.Title}: {w}");
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    break;
                }
                catch (ZsoTooLargeException)
                {
                    // Its own text says "grave como ISO com OPL antigo", which makes no sense for a game already on the stick.
                    anyFailed = true;
                    problems.Add($"{row.Title}: {Strings.Convert_ZsoTooLarge}");
                }
                catch (Exception e) when (ErrorText.IsDiskFull(e))
                {
                    anyFailed = true;
                    ErrorReporter.Record(e, Strings.Convert_DiskFull);
                    problems.Add($"{row.Title}: {Strings.Convert_DiskFull}");
                    retry.Add(row);
                }
                catch (Exception e)
                {
                    anyFailed = true;
                    problems.Add($"{row.Title}: {ErrorReporter.Banner(e, Strings.Convert_Failed)}");
                    retry.Add(row);
                }
            }
            reread = await RescanAsync();
        }
        finally
        {
            _convertCts = null;
            IsConverting = false;
            IsPanelBusy = false;
            ProgressText = null;
            StageText = null;
            SpeedText = null;
            ProgressPercent = 0;
            EndOperation(op, anyFailed && !cancelled);
        }

        if (_closingDuringConvert)
        {
            _closingDuringConvert = false;
            return;
        }
        if (problems.Count > 0 || notes.Count > 0 || fullReport)
        {
            var doneText = string.Format(Format.Culture, Strings.Convert_ReportDone, converted);
            if (fullReport)
            {
                if (todo.Count - converted - problems.Count is var left and > 0)
                    doneText += " " + string.Format(Format.Culture, Strings.Convert_ReportNotDone, left);
                if (converted > 0 && RefreshTarget() is { } after && after.FreeBytes > target.FreeBytes)
                    doneText += " " + string.Format(Format.Culture, Strings.Convert_ReportFreed, Format.Size(after.FreeBytes - target.FreeBytes));
            }
            if (problems.Count > 0)
            {
                _dialogs.ShowError(ReportLines.AsError(Strings.Convert_SomeFailedWhat, doneText, [.. problems, .. notes]));
            }
            else
            {
                var lines = new List<string> { doneText };
                lines.AddRange(ReportLines.Capped(notes));
                _dialogs.ShowReport(Strings.Convert_ReportTitle, lines);
            }
        }
        var done = converted switch
        {
            0 => "",
            1 => Strings.Convert_DoneOne,
            var n => string.Format(Format.Culture, Strings.Convert_DoneMany, n),
        };
        if (cancelled) SetStatusAfter(reread, $"{done} {Strings.Convert_Cancelled}".Trim());
        else if (problems.Count > 0) SetStatusAfter(reread, $"{done} {Strings.Convert_SomeFailed}".Trim(), isError: true);
        else SetStatusAfter(reread, done);

        if (cancelled || retry.Count == 0 || !SameRoot(Target, t)) return;
        var names = string.Join(Environment.NewLine, ReportLines.Capped(retry.Select(r => r.Title).ToList()));
        if (!_dialogs.Confirm(string.Format(Format.Culture, Strings.Convert_RetryAsk, names))) return;
        // The list was read again: the same games are found by their file, which stays where it was when a conversion fails
        // (by their code for split games, which all share ul.cfg as their path).
        var keys = retry.Select(r => StickExam.KeyOf(r.Model)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var again = Installed.Where(g => keys.Contains(StickExam.KeyOf(g.Model))).ToList();
        if (again.Count > 0) await RunConversionAsync(t, RefreshTarget() ?? target, again, fullReport);
    }

    // ---- Limpar sobras

    /// <summary>
    /// "Limpar sobras…": art, configs, cheats and memory cards of games no longer on the stick. Looks at a fresh reading of
    /// the stick (never the list on screen), shows what it found with a box per item, asks once more and deletes the checked ones.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseDrive))]
    private async Task LeftoversAsync()
    {
        if (Target is not { } t) return;

        // The panel stays busy from the first reading to the end, so nothing else touches the stick meanwhile.
        IsPanelBusy = true;
        string? status = null;
        var statusIsError = false;
        var reread = false;
        var rereadWanted = false;
        try
        {
            IReadOnlyList<Leftover>? found = await FindFreshAsync(t.Root, e => { status = e; statusIsError = true; });
            if (found is null) { SetStatus(status!, isError: true); return; }
            if (!SameRoot(Target, t)) return; // the drive changed while it read
            if (found.Count == 0) { SetStatus(Strings.Leftovers_None); return; }

            var vm = new LeftoversViewModel(found);
            if (!_dialogs.PickLeftovers(vm)) return;
            if (!SameRoot(Target, t)) { SetStatus(StickGameEdits.StickMissingText, isError: true); return; }
            var picked = vm.Chosen;
            if (picked.Count == 0) return;

            var question = IsNetworkLibrary
                ? picked.Count == 1 ? Strings.Net_LeftoversOne : string.Format(Format.Culture, Strings.Net_LeftoversMany, picked.Count)
                : picked.Count == 1 ? Strings.Leftovers_ConfirmOne
                : string.Format(Format.Culture, Strings.Leftovers_ConfirmMany, picked.Count);
            if (vm.ChosenHasCards) question += Strings.Leftovers_ConfirmCards;
            if (!_dialogs.ConfirmDanger(question, Strings.Delete_Confirm)) return;
            if (!SameRoot(Target, t)) { SetStatus(StickGameEdits.StickMissingText, isError: true); return; }

            // The window may have been open for a while: look again and delete only what is still a leftover.
            var fresh = await FindFreshAsync(t.Root, e => { status = e; statusIsError = true; });
            if (fresh is null) { SetStatus(status!, isError: true); return; }
            if (!SameRoot(Target, t)) { SetStatus(StickGameEdits.StickMissingText, isError: true); return; }
            var stillLeft = fresh.Select(l => l.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var chosen = picked.Where(p => stillLeft.Contains(p.Path)).ToList();
            var skipped = picked.Count - chosen.Count;
            if (chosen.Count == 0) { SetStatus(Strings.Leftovers_AllSkipped); return; }

            IReadOnlyList<string> failures;
            try
            {
                failures = await UseDriveAsync(() => _backend.DeleteLeftovers(t.Root, chosen));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failures = [ErrorReporter.Banner(e, Strings.Games_DeletePlanFailed)];
            }
            rereadWanted = true;
            reread = await RescanAsync();

            if (failures.Count == 1 && failures[0] == StickGameEdits.StickMissingText) { SetStatus(StickGameEdits.StickMissingText, isError: true); return; }
            var done = string.Format(Format.Culture, Strings.Leftovers_Done, Math.Max(0, chosen.Count - failures.Count));
            if (skipped > 0) done += " " + string.Format(Format.Culture, Strings.Leftovers_Skipped, skipped);
            if (failures.Count == 0)
            {
                status = done;
            }
            else
            {
                _dialogs.ShowError(ReportLines.AsError(Strings.Leftovers_SomeFailedWhat, done, [.. failures.Select(f => Words(f)!)]));
                status = $"{done} {Strings.Leftovers_SomeFailed}";
                statusIsError = true;
            }
        }
        finally
        {
            IsPanelBusy = false;
        }
        if (status is null) return;
        if (rereadWanted) SetStatusAfter(reread, status, statusIsError);
        else SetStatus(status, statusIsError);
    }

    /// <summary>
    /// A fresh reading of the stick (never the list on screen) and the leftovers in it. Null, after reporting the reason
    /// through <paramref name="fail"/>, when the stick could not be read or the search was refused.
    /// </summary>
    private async Task<IReadOnlyList<Leftover>?> FindFreshAsync(string root, Action<string> fail)
    {
        try
        {
            // A failed reading must never end as "every art is a leftover": it stops here.
            var scan = await ReadDriveAsync(() => _backend.Scan(root));
            return await ReadDriveAsync(() => _backend.FindLeftovers(root, scan.Games));
        }
        catch (StickEditException e) { fail(ErrorReporter.DoText(e)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { fail(ErrorReporter.Banner(e, Strings.Games_ScanFailed)); }
        return null;
    }
}
