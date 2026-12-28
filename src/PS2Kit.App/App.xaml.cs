using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PS2Kit.App.Elevation;
using PS2Kit.App.Errors;
using PS2Kit.App.Progress;
using PS2Kit.App.Services;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Capacity;
using PS2Kit.Core.Check;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.MemoryCards;
using PS2Kit.Core.Net;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Settings;
using PS2Kit.Core.Sharing;
using PS2Kit.Core.Snes;
using PS2Kit.Core.Updates;
using PS2Kit.Core.Themes;

namespace PS2Kit.App;

public partial class App : Application
{
    // Uma instância só: a leitura do pendrive limpa as partes ".part" que o próprio app grava, e uma
    // segunda janela apagaria as partes já terminadas de uma cópia em andamento na primeira.
    private static Mutex? _singleInstance;

    /// <summary>The option that shows "Usar pasta (teste)…" in the distributed program.</summary>
    internal const string TestFolderSwitch = "--pasta-teste";

    /// <summary>
    /// "Usar pasta (teste)…" writes on any folder of the PC, so who downloads the program does not see it: only a development
    /// build shows it, or the program started with <see cref="TestFolderSwitch"/>.
    /// </summary>
    internal static bool TestFolderAllowed(IReadOnlyList<string> args, bool developmentBuild = IsDevelopmentBuild) =>
        developmentBuild || args.Any(a => string.Equals(a, TestFolderSwitch, StringComparison.OrdinalIgnoreCase));

#if DEBUG
    private const bool IsDevelopmentBuild = true;
#else
    private const bool IsDevelopmentBuild = false;
#endif

    protected override void OnStartup(StartupEventArgs e)
    {
        // Before any text: the elevated copy below and the "already open" box read them too. The elevated copy takes the
        // language of its request afterwards. --lang= wins; while English is hidden, always Portuguese (see Language.ForStart).
        Language.Apply(Language.ForStart(e.Args, new SettingsStore(ClientDataPaths.Default.Settings).Load().Language,
            System.Globalization.CultureInfo.CurrentUICulture, PendingFeatures.For(e.Args)));

        // The elevated copy that formats one disk: no window, no message, and never the "only one copy" rule below.
        // Off the UI thread, because the Windows storage calls do not need a window thread.
        if (FormatWorker.ExitCodeFor(
                e.Args,
                args => Task.Run(() => FormatWorker.ForThisPc().Run(args)).GetAwaiter().GetResult(),
                error => FormatWorker.LogCrash(DiskLog.Default(), e.Args, error)) is { } code)
        {
            Shutdown(code);
            return;
        }

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\PS2Kit.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            DialogService.ShowPlain(Strings.App_AlreadyRunning);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        // Light colours, or the Windows High Contrast ones, and follow Windows changing it while the program runs.
        Themes.ThemeManager.Attach(this);
        Views.AccessKeyGuard.Register();
        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            // A plain box with no owner: this runs on whatever thread failed, where no window of ours may be touched.
            if (args.ExceptionObject is Exception ex)
                ReportFatal(ex, text => MessageBox.Show(text, Strings.App_Title, MessageBoxButton.OK, MessageBoxImage.Error));
        };

        var http = new HttpSource();
        // The lists of originals (PS2, PS1, Super Nintendo): one for every screen, downloaded only when the person asks.
        var romLists = new RomLists(Path.Combine(AppPaths.DataDir, "redump"), http);
        var catalog = new ArtCatalog(http);
        // OPL reads only PNG: every art PS2 Kit writes goes through this.
        var artConverter = new WpfArtConverter();
        // The network library rule, built below; the art writer asks it, at each write, how a file of a root is replaced.
        WriteRules rules = null!;
        var installer = new ArtInstaller(http, artConverter) { FilesFor = root => rules.FilesFor(root) };
        var dialogs = new DialogService();
        var disks = new WmiDiskCatalog();
        var drives = new DriveService(disks);
        var art = new ArtService(catalog, installer, rules: new Lazy<WriteRules>(() => rules));
        // One formatting client for the whole program: the update screen formats through the very instance of the
        // Formatar screen, so what it remembers of this session (disks left in doubt) holds for both.
        // The same list for every place that decides "may this disk be formatted?": Windows and PS2 Kit, plus the disks
        // of the user's games folders and of the stick backups still needed. Read again on every use.
        var dataPaths = ClientDataPaths.Default;
        Func<ProtectedPaths> protectedPaths = () => ProtectedPaths.Current().WithUserFolders(UserDataFolders.Read(dataPaths));
        // What is built but still hidden, for this start: the goal "HD interno do PS2" also with --hd-interno. The screen and
        // the formatting client get the same answer, so a hidden goal is neither offered nor sent to Windows.
        var pending = PendingFeatures.For(e.Args);
        var formatClient = new FormatClient(disks, protectedPaths, pending);
        Func<string, DriveType> driveType = root => new DriveInfo(root).DriveType;
        // One title list for the whole program: the Jogos screen and the update screen share it (and its one download).
        var titles = new SharedTitles(http);
        // PS1 art comes from its own catalog with its own cache, so it never mixes with the PS2 art of the same code.
        var ps1Catalog = new ArtCatalog(http, Path.Combine(AppPaths.CacheDir, "ps1"), ArtSourceConfig.LoadDefault().ForPs1());
        var ps1Adder = new Ps1Adder(new Ps1AssetStore(http, Path.Combine(AppPaths.DataDir, "ps1")), ps1Catalog, installer);
        // Windows' questions about the Recycle Bin belong to the main window, which does not exist yet: looked up when used.
        var recycleBin = new RecycleBin(() => MainWindow is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero);
        var client = new ClientBackend(
            dataPaths,
            new ClientPorts(new WindowsVolumeReader(), new WindowsDiskOfPath(), FragmentationChecker.CountExtents,
                new LazyGameAdder(titles, catalog, installer), new CatalogArtFiller(catalog, installer, async ct => await titles.GetAsync(ct)), () => DateTime.UtcNow, ps1Adder)
            {
                // The job shows a fixed reason instead of Windows' own text: that text goes to the error record.
                OnHiddenError = e => ErrorReporter.Record(e, Strings.Client_ItemFailedRecord),
            },
            new OneReadingCatalog(disks, TimeSpan.FromSeconds(30)), protectedPaths, driveType, ClientBackend.LocalBackupRoots,
            formatClient, async ct => await titles.GetAsync(ct), recycleBin, romLists);
        // The network library (stage 12) counts only with its switch on; off, a saved one is kept but never used. The PS2 and
        // PS1 games folders and the backups are its limits; its disk is protected from formatting either way (UserDataFolders).
        rules = new WriteRules(
            () => pending.NetworkLibrary ? client.LoadSettings().NetworkFolder : null,
            new NetworkLibrary(new WindowsFolderFacts(new OneReadingCatalog(disks, TimeSpan.FromSeconds(30)))),
            () => NetworkLibraryLimits.ForThisPc(UserDataFolders.Games(dataPaths)),
            recycleBin,
            () => { var s = client.LoadSettings(); return [s.LibraryFolder, s.Ps1Folder]; });
        var vmcStore = new VmcStore(FragmentationChecker.CountExtents);
        // The taskbar button belongs to the main window, which does not exist yet: it is looked up when a job reports.
        var taskbar = new TaskbarProgress(() => MainWindow?.TaskbarItemInfo);
        // The choice between the tested versions (the default) and the newest ones is read from the settings at each action.
        // The Super Nintendo emulator is in its catalog only while that function is shown.
        var appCenter = new AppCenter(http, Path.Combine(AppPaths.CacheDir, "apps"), () => DateTimeOffset.UtcNow,
            newest: () => client.LoadSettings().NewestApps, superNintendo: pending.SuperNintendo,
            covers: new WpfAppCoverMaker());
        var main = new MainViewModel(
            new DriveViewModel(drives, dialogs) { ShowTestFolder = TestFolderAllowed(e.Args), NetworkItem = () => rules.DriveItem() },
            new GamesViewModel(new GamesBackend(titles, catalog, ps1Catalog, installer,
                // The library comes from the update screen's own backend: one index file, one reading.
                () => client.LoadSettings().LibraryFolder,
                (folder, ct) => client.LoadLibraryAsync(folder, new Progress<(int Done, int Total)>(), ct),
                new GameConfigStore(vmcStore) { FilesFor = rules.FilesFor }, vmcStore,
                new WideCheatClient(http, Path.Combine(AppPaths.CacheDir, "cheats"), () => DateTimeOffset.UtcNow), romLists: romLists, rules: rules,
                // Correções prontas de PS1 (stage 16): only the folder of the pack is kept; nothing is ever written there.
                fixesFolder: (() => client.LoadSettings().Ps1FixesFolder,
                    folder => client.SaveSettings(client.LoadSettings() with { Ps1FixesFolder = folder }))), art, drives, dialogs,
                new ArtService(ps1Catalog, installer, rules: new Lazy<WriteRules>(() => rules)), new OpticalDriveService(), taskbar,
                new MemoryCardBackend(vmcStore, new MemoryCardStore(FragmentationChecker.CountExtents,
                    path => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace, () => DateTimeOffset.UtcNow), titles, rules), ps1Fixes: pending.Ps1Fixes)
            {
                // "Conferir cópia" opens the downloads page of Redump; the person downloads the list there.
                OpenPage = new ShellService().OpenPage,
                IsNetworkLibraryRoot = rules.IsLibrary,
                DriveCheckFix = (root, fix) =>
                {
                    rules.RequireCheckFix(root, fix);
                    if (fix.Kind == FixKind.ConvertArt) ArtRepair.Apply(root, fix, artConverter);
                    else DriveCheckFixer.Apply(root, fix, rules.FilesFor(root));
                },
            },
            // As long as one WMI query may take by itself: shorter would call a slow hard drive a failure.
            new FormatViewModel(new OneReadingCatalog(disks, TimeSpan.FromSeconds(30)), protectedPaths, driveType, formatClient,
                (root, progress, ct) => new CapacityTester(new FolderTestStore(root)).RunAsync(progress, ct), dialogs, pending: pending)
            {
                // "Como usar o HD interno" opens its page of the program's repository.
                OpenPage = new ShellService().OpenPage,
            },
            new ClientViewModel(client, art, dialogs, taskbar),
            // The card of the network library exists only while its switch is on.
            new SettingsViewModel(client, dialogs, taskbar: taskbar,
                network: pending.NetworkLibrary ? new NetworkChoice(rules.Rule, rules.Limits) : null, nests: rules.Rule.Nests,
                canSwitchLanguage: pending.English, superNintendo: pending.SuperNintendo),
            new AppsViewModel(new AppsBackend(appCenter), dialogs, () => client.LoadSettings().ChecksAppsOnOpen(), taskbar,
                // The Super Nintendo section exists only while its switch is on.
                snes: pending.SuperNintendo
                    ? new SnesBackend(appCenter, installer, rules, client.LoadSettings, client.SaveSettings, AppPaths.DataDir,
                        new Translations(http, AppPaths.CacheDir), new ShellService().OpenPage, new OtherConsoleCovers(http), romLists)
                    : null),
            new ThemesViewModel(new ThemesBackend(new ThemeLab(http)), dialogs, taskbar, new ShellService()));

        // What a screen starts and does not wait for reports its failure at once, on the screen thread.
        main.ReportUnexpected = ShowUnexpected;
        // "Conferir o que foi gravado" (Settings): applied now and each time the box changes.
        PS2Kit.Core.Copy.WriteVerification.Skip = client.LoadSettings().SkipWriteCheck;
        main.Settings.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName == nameof(SettingsViewModel.VerifyWrites))
                PS2Kit.Core.Copy.WriteVerification.Skip = !main.Settings.VerifyWrites;
        };
        var updates = new ProgramUpdates(http, Path.Combine(AppPaths.CacheDir, "versao-nova.json"), () => DateTimeOffset.UtcNow);
        main.FindNewerVersion = version => Task.Run(() => updates.NewerThanAsync(version, CancellationToken.None));
        var window = new MainWindow { DataContext = main };
        MainWindow = window;
        window.Show();
        main.Drive.Refresh.Execute(null);
        // A half-done update job and the old backups are looked at once the window is up. Fire and forget on purpose:
        // the program opens whatever happens in there.
        _ = RunStartupAsync(main.StartupAsync, ShowUnexpected);
        // Apart from the rest: the internet may take its time, and a failure here is nobody's problem (only recorded).
        _ = RunStartupAsync(main.LookForUpdateAsync, LogOnly);
    }

    /// <summary>
    /// Runs what the program does after its window is shown, and never lets it end the program: an unexpected failure
    /// is reported the way every other unexpected error is (the friendly message), and the program carries on.
    /// </summary>
    internal static async Task RunStartupAsync(Func<Task> startup, Action<Exception> report)
    {
        try
        {
            await startup();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            report(e);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstance is not null)
        {
            try { _singleInstance.ReleaseMutex(); } catch (ApplicationException) { }
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowUnexpected(e.Exception);
        e.Handled = true;
    }

    /// <summary>A background task failed and nobody awaited it: same friendly message, shown on the UI thread.</summary>
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        var error = e.Exception.InnerExceptions.Count == 1 ? e.Exception.InnerExceptions[0] : e.Exception;
        LogOnly(error);
        e.SetObserved();
        Dispatcher.BeginInvoke(() => ShowUnexpected(error));
    }

    /// <summary>The Jogos screen's way of adding games, built when the update job first adds one.</summary>
    private sealed class LazyGameAdder(SharedTitles titles, ArtCatalog catalog, ArtInstaller installer) : IGameAdder
    {
        private async Task<AddGamesAdder> AdderAsync(CancellationToken ct) =>
            new(new AddGamesService(await titles.GetAsync(ct).ConfigureAwait(false), catalog, installer, new GameCopier()));

        public async Task<IReadOnlyList<PendingGame>> PrepareAsync(IReadOnlyList<string> isoPaths, DriveTarget target,
            IReadOnlyDictionary<string, string>? titles, CancellationToken ct) =>
            await (await AdderAsync(ct).ConfigureAwait(false)).PrepareAsync(isoPaths, target, titles, ct).ConfigureAwait(false);

        public async Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, IProgress<CopyProgress> progress, CancellationToken ct) =>
            await (await AdderAsync(ct).ConfigureAwait(false)).AddAsync(game, target, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Records the error and shows the one error window; never throws, whatever goes wrong while showing.</summary>
    internal static void ShowUnexpected(Exception error) => Report(error, () => new DialogService(), () => ErrorLog.Default);

    /// <summary>The log and the window are built inside the guard too: even they may throw, and this runs in the exception handlers.</summary>
    internal static void Report(Exception error, Func<IDialogService> dialogs, Func<ErrorLog> log, Action<string>? lastResort = null)
    {
        try
        {
            var info = ErrorText.For(error, Strings.Error_Unexpected);
            try { log().Write(info, error); }
            catch (Exception) { /* the record is best effort */ }
            dialogs().ShowError(info);
        }
        catch (Exception)
        {
            // The error window itself failed: the plain box is the last resort, and it must not throw either.
            try
            {
                var text = Strings.Error_Unexpected + Environment.NewLine + Environment.NewLine + Strings.Error_DoUnknown;
                if (lastResort is not null) lastResort(text);
                else DialogService.ShowPlain(text, isError: true);
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// A failure outside the screen thread that Windows is about to end the program for: the record first, then one plain
    /// sentence, so that the window does not just vanish. Never throws.
    /// </summary>
    internal static void ReportFatal(Exception error, Action<string> show)
    {
        LogOnly(error);
        try { show(Strings.Error_Fatal); }
        catch (Exception) { /* nothing else can be done: the program is ending */ }
    }

    /// <summary>Log only, never throws: used where no window can be shown (any thread, program already ending).</summary>
    internal static void LogOnly(Exception error)
    {
        try { ErrorLog.Default.Write(ErrorText.For(error, Strings.Error_Unexpected), error); }
        catch (Exception) { }
    }
}
