using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// Main window: left navigation ("Atualizar pendrive", "Jogos", "Apps", "Temas", "Formatar", "Configurações"), the chosen
/// drive on top, and the rule that only one of the screens uses a drive at a time.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(DriveViewModel drive, GamesViewModel games, FormatViewModel format, ClientViewModel client, SettingsViewModel settings,
        AppsViewModel apps, ThemesViewModel themes)
    {
        Drive = drive;
        Games = games;
        FormatPage = format;
        Client = client;
        Settings = settings;
        Apps = apps;
        Themes = themes;
        CurrentPage = client;
        Games.DriveBar = drive;
        Client.DriveBar = drive;
        Apps.DriveBar = drive;
        Themes.DriveBar = drive;
        ShowClient = new RelayCommand(() => CurrentPage = Client);
        ShowGames = new RelayCommand(() => CurrentPage = Games);
        RefreshCurrent = new RelayCommand(() => RefreshCommandOfPage()?.Execute(null), () => RefreshCommandOfPage()?.CanExecute(null) == true);
        AddFilesCurrent = new RelayCommand(() => Games.AddFilesCommand.Execute(null), () => IsGamesPage && Games.AddFilesCommand.CanExecute(null));
        Drive.TargetChanged = async target =>
        {
            // The network library is only for games: the other screens see no drive while it is chosen.
            var stick = target is not null && Games.IsNetworkLibraryRoot?.Invoke(target.Root) == true ? null : target;
            await Task.WhenAll(Games.SetDriveAsync(target), Client.SetDriveAsync(stick), Apps.SetDriveAsync(stick), Themes.SetDriveAsync(stick));
            OnPropertyChanged(nameof(CurrentDriveText));
        };
        Games.PropertyChanged += OnGamesChanged;
        Games.DriveWritten += StickWritten;
        FormatPage.DiskChanged = Drive.Forget;
        FormatPage.PropertyChanged += OnFormatChanged;
        Client.PropertyChanged += OnClientChanged;
        Settings.PropertyChanged += OnSettingsChanged;
        Apps.PropertyChanged += OnAppsChanged;
        Themes.PropertyChanged += OnThemesChanged;
        Client.OpenSettings = () => CurrentPage = Settings;
        Settings.ClientBusy = () => Client.HoldsStick || Client.IsRunning;
        Settings.LibraryChanged += () => Forget(Client.LibraryChangedAsync());
        Settings.LibraryRenamed += () => Forget(Client.LibraryRenamedAsync());
        Settings.LibraryCopiesChecked += () => Forget(Client.ShowCopyChecksAsync());
        Settings.Ps1Changed += () => Forget(Client.LibraryChangedAsync());
        Settings.NetworkFolderChanged += () => Forget(Drive.RefreshAsync());
    }

    /// <summary>
    /// How a failure of something started and not waited for is told (the program sets the error window). Without it the
    /// failure is only recorded.
    /// </summary>
    public Action<Exception>? ReportUnexpected { get; set; }

    /// <summary>For a task nobody waits for: its failure is reported at once, not when the garbage collector finds it.</summary>
    private void Forget(Task task) => _ = ObserveAsync(task);

    /// <summary>Waits for the task and reports its failure (never a cancellation); the task returned never fails.</summary>
    internal async Task ObserveAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (ReportUnexpected is { } report) report(e);
            else Errors.ErrorReporter.Record(e, Strings.Error_Unexpected);
        }
    }

    public DriveViewModel Drive { get; }
    public GamesViewModel Games { get; }
    public FormatViewModel FormatPage { get; }
    public ClientViewModel Client { get; }
    public SettingsViewModel Settings { get; }
    public AppsViewModel Apps { get; }
    public ThemesViewModel Themes { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGamesPage), nameof(IsFormatPage), nameof(IsClientPage), nameof(IsAppsPage), nameof(IsThemesPage), nameof(IsSettingsPage), nameof(BusyNotice))]
    public partial object CurrentPage { get; set; }

    // Files of the library may have come or gone while another page was shown: Configurações counts them again.
    partial void OnCurrentPageChanged(object value)
    {
        if (Settings is not null && ReferenceEquals(value, Settings)) Settings.Refresh();
        if (Client is not null && ReferenceEquals(value, Client)) _clientOpening = ObserveAsync(Client.ShownAsync());
    }

    /// <summary>Bound two-way to the navigation buttons: checking one shows its page.</summary>
    public bool IsGamesPage
    {
        get => ReferenceEquals(CurrentPage, Games);
        set { if (value) CurrentPage = Games; }
    }

    /// <summary>Opening the tab reads the stick (and looks for new versions when the setting says so).</summary>
    public bool IsAppsPage
    {
        get => ReferenceEquals(CurrentPage, Apps);
        set
        {
            if (!value || IsAppsPage) return;
            CurrentPage = Apps;
            _appsOpening = ObserveAsync(Apps.OpenedAsync());
        }
    }

    private Task _appsOpening = Task.CompletedTask;

    private Task _clientOpening = Task.CompletedTask;

    /// <summary>The last reading made by showing the update tab after another tab wrote on the stick (tests wait for it).</summary>
    internal Task ClientOpening => _clientOpening;

    /// <summary>
    /// Jogos, Apps or Temas wrote on the stick: the reading of step 1 of the update tab is old. It is read again when
    /// the tab is shown (now, if it is on screen). From step 2 on those tabs are locked, so nothing writes then.
    /// </summary>
    private void StickWritten()
    {
        Client.StickWritten();
        if (IsClientPage) _clientOpening = ObserveAsync(Client.ShownAsync());
    }

    /// <summary>The last reading made by opening the Apps tab (tests wait for it).</summary>
    internal Task AppsOpening => _appsOpening;

    /// <summary>Opening the tab reads the stick and, the first time, the list of ThemeLab PS.</summary>
    public bool IsThemesPage
    {
        get => ReferenceEquals(CurrentPage, Themes);
        set
        {
            if (!value || IsThemesPage) return;
            CurrentPage = Themes;
            Forget(Themes.OpenedAsync());
        }
    }

    public bool IsClientPage
    {
        get => ReferenceEquals(CurrentPage, Client);
        set { if (value) CurrentPage = Client; }
    }

    public bool IsSettingsPage
    {
        get => ReferenceEquals(CurrentPage, Settings);
        set { if (value) CurrentPage = Settings; }
    }

    /// <summary>Opening the screen reads the disks again: the stick was probably plugged in just now.</summary>
    public bool IsFormatPage
    {
        get => ReferenceEquals(CurrentPage, FormatPage);
        set
        {
            if (!value || IsFormatPage) return;
            CurrentPage = FormatPage;
            Forget(FormatPage.RefreshAsync());
        }
    }

    /// <summary>What holds the window open; null when nothing does. The decision is <see cref="AllowsClosing"/>.</summary>
    public string? CloseRefusal =>
        FormatPage.IsFormatting || Client.IsFormatting ? Strings.Main_CloseWhileFormatting
        : FormatPage.IsTesting ? Strings.Main_CloseWhileTesting
        : null;

    /// <summary>
    /// Whether the window may close as far as formatting and testing go. A formatting that went silent for long does not
    /// hold the window for ever: closing asks first, and neither cancels nor kills anything.
    /// </summary>
    /// <param name="ask">Yes/No question; true for Yes.</param>
    /// <param name="tell">Shows why not.</param>
    public bool AllowsClosing(Func<string, bool> ask, Action<string> tell)
    {
        // The update job copying: it is saved as it goes and picks up where it stopped at the next opening.
        if (CloseRefusal is null)
            return (!Client.IsRunning || ask(Strings.Main_CloseWhileClientWork)) && (!Apps.IsWriting || ask(Strings.Main_CloseWhileAppsWork))
                && (!Themes.IsWriting || ask(Strings.Main_CloseWhileThemesWork))
                // What has no cancelling of its own (covers, rename, delete, leftovers, memory card; names of the library): ask.
                // A conversion is not here: it is cancelled and waited for (CloseStopQuestion).
                && (!Games.IsPanelBusy || Games.IsConverting || ask(Strings.Main_CloseWhileGamesWork))
                && (!Settings.IsOrganizing || Settings.IsConvertingZso || ask(Strings.Main_CloseWhileLibraryWork));
            // "Conferir as cópias" only reads, and keeps each sum as soon as it is read: closing loses at most the game being read.
        if (FormatPage.SilenceText is not null)
        {
            if (!ask(Strings.Main_CloseWhileSilent)) return false;
            if (FormatPage.SilenceText is not null) return true;
            // News arrived, or it ended, while the question was open: the answer was about something else.
        }
        if (CloseRefusal is { } refusal) tell(refusal);
        return false;
    }

    /// <summary>
    /// The question for a job that closing must cancel and wait for (the copy queue, a conversion on the stick or in the
    /// library), so that it cleans up what it left half-written; null when there is none. After a Yes: <see cref="StopForClosingAsync"/>.
    /// </summary>
    public string? CloseStopQuestion =>
        Games.IsAdding ? Strings.Main_CloseWhileCopying
        : Games.IsConverting || Settings.IsConvertingZso ? Strings.Main_CloseWhileConverting
        : null;

    /// <summary>Cancels those jobs and returns when they have really stopped (partial files removed).</summary>
    public async Task StopForClosingAsync()
    {
        await Games.CancelAddingAndWaitAsync();
        await Games.CancelConvertAndWaitAsync();
        await Settings.CancelZsoAndWaitAsync();
    }

    /// <summary>For the other screens, which are blocked meanwhile.</summary>
    public string? BusyNotice =>
        FormatPage.IsBusy ? (IsFormatPage ? null : FormatPage.IsFormatting ? Strings.Main_FormattingNotice : Strings.Main_TestingNotice)
        : Client.IsRunning && !IsClientPage ? Strings.Main_ClientNotice
        : Apps.IsWriting && !IsAppsPage ? Strings.Main_AppsNotice
        : Themes.IsWriting && !IsThemesPage ? Strings.Main_ThemesNotice
        : Settings.IsOrganizing && !IsSettingsPage ? Strings.Main_LibraryNotice
        : null;

    /// <summary>
    /// Why the Formatar screen is locked, for its banner (bound from <c>FormatView.xaml</c> through the window): the
    /// reading or copy of Jogos, the conversion or organizing of the library, the update job or a panel action.
    /// </summary>
    public string FormatLockNotice =>
        Games.IsUsingDrive ? Strings.Format_LockedNotice
        : Settings.IsOrganizing ? Strings.Games_WaitForLibrary
        : Client.IsRunning ? Strings.Games_WaitForClient
        : Apps.IsBusy || Themes.IsBusy ? Strings.Games_WaitForPanel
        : Strings.Format_LockedNotice;

    /// <summary>
    /// When the program opens: a half-done update job opens its screen, and backups older than 1 day are offered for
    /// cleanup ("Agora não" asks again next time).
    /// </summary>
    public async Task StartupAsync()
    {
        await Client.CheckPendingAsync();
        if (Client.PendingText is not null) CurrentPage = Client;
        await Client.OfferCleanupAsync();
    }

    /// <summary>
    /// Asks whether a version above the one given was published (null: nothing to say); set by the program. Without it nothing
    /// is asked.
    /// </summary>
    public Func<string, Task<Version?>>? FindNewerVersion { get; set; }

    /// <summary>The version the notice talks about; null when there is nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UpdateText))]
    [NotifyCanExecuteChangedFor(nameof(SeeUpdateCommand))]
    public partial Version? NewVersion { get; private set; }

    /// <summary>"Há uma versão nova do PS2 Kit: 0.13.0. Você está usando a 0.12.0."; null hides the strip.</summary>
    public string? UpdateText => NewVersion is not { } v ? null
        : string.Format(Format.Culture, Strings.Update_Text, v.ToString(3), AppInfo.Version);

    /// <summary>When the program opens, unless the box in Configurações is off: then nothing leaves this PC.</summary>
    public async Task LookForUpdateAsync()
    {
        if (!Settings.CheckProgramUpdates || FindNewerVersion is not { } find) return;
        var found = await find(AppInfo.Version);
        // The box may have been turned off while the answer was on its way.
        if (Settings.CheckProgramUpdates) NewVersion = found;
    }

    private bool HasUpdate() => NewVersion is not null;

    /// <summary>Opens the "Atualizar" page of the site in the browser; downloads nothing.</summary>
    [RelayCommand(CanExecute = nameof(HasUpdate))]
    private void SeeUpdate()
    {
        if (NewVersion is not null) Settings.OpenPage(ProductInfo.UpdatePageUrl((Strings.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "en"));
    }

    /// <summary>"Agora não": hides the strip until the program opens again.</summary>
    [RelayCommand]
    private void HideUpdate() => NewVersion = null;

    public IRelayCommand ShowClient { get; }
    public IRelayCommand ShowGames { get; }

    /// <summary>F5: "Atualizar" of the screen in front (Jogos reads the stick again, Apps rereads the stick from the cache (never GitHub), Temas rereads the stick and the site, Atualizar pendrive rereads the drive list); nothing on the other screens.</summary>
    public IRelayCommand RefreshCurrent { get; }

    /// <summary>Ctrl+O: "Escolher ISOs…" of Jogos; nothing on the other screens.</summary>
    public IRelayCommand AddFilesCurrent { get; }

    private System.Windows.Input.ICommand? RefreshCommandOfPage() =>
        IsGamesPage ? Games.RefreshCommand : IsAppsPage ? Apps.RereadCommand : IsThemesPage ? Themes.RefreshCommand : IsClientPage ? Drive.Refresh : null;

    public string CurrentDriveText => Games.Target is not { } t || Drive.Selected is not { } d
        ? Strings.Main_NoDrive
        : string.Format(Format.Culture, Strings.Main_DriveLine, d.Name, d.FileSystem, Format.Size(t.FreeBytes));

    private void OnGamesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GamesViewModel.IsUsingDrive)) UpdateLocks();
        if (e.PropertyName == nameof(GamesViewModel.Target))
        {
            Drive.ShowFreeSpace(Games.Target);
            OnPropertyChanged(nameof(CurrentDriveText));
        }
    }

    private void OnFormatChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FormatViewModel.IsBusy)) return;
        UpdateLocks();
        OnPropertyChanged(nameof(BusyNotice));
    }

    private void OnClientChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ClientViewModel.HoldsStick)) UpdateLocks();
        if (e.PropertyName != nameof(ClientViewModel.IsRunning)) return;
        UpdateLocks();
        OnPropertyChanged(nameof(BusyNotice));
        if (!Client.IsRunning) _gamesRefresh = RefreshGamesAfterClientAsync();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.CheckProgramUpdates) && !Settings.CheckProgramUpdates) NewVersion = null;
        if (e.PropertyName != nameof(SettingsViewModel.IsOrganizing)) return;
        UpdateLocks();
        OnPropertyChanged(nameof(BusyNotice));
    }

    private void OnAppsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppsViewModel.IsBusy)) UpdateLocks();
        if (e.PropertyName == nameof(AppsViewModel.IsWriting))
        {
            OnPropertyChanged(nameof(BusyNotice));
            if (!Apps.IsWriting) StickWritten();
        }
    }

    private void OnThemesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ThemesViewModel.IsBusy)) UpdateLocks();
        if (e.PropertyName == nameof(ThemesViewModel.IsWriting))
        {
            OnPropertyChanged(nameof(BusyNotice));
            if (!Themes.IsWriting) StickWritten();
        }
    }

    private Task _gamesRefresh = Task.CompletedTask;

    /// <summary>The last re-reading of the Jogos screen after a update job (tests wait for it).</summary>
    internal Task GamesRefresh => _gamesRefresh;

    /// <summary>
    /// The update job changed the stick (maybe formatted it, maybe with another file system): the Jogos screen reads
    /// it again. Only Jogos: the update screen keeps its result, so the drive is not forgotten.
    /// </summary>
    private async Task RefreshGamesAfterClientAsync()
    {
        if (Games.Target is not { } old) return;
        try
        {
            var fresh = await Task.Run(() => Drive.ReadTarget(old.Root));
            if (Client.IsRunning || !string.Equals(Games.Target?.Root, old.Root, StringComparison.OrdinalIgnoreCase)) return;
            await Games.SetDriveAsync(fresh);
            OnPropertyChanged(nameof(CurrentDriveText));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Jogos keeps what it had; choosing the drive on top reads it again.
        }
    }

    private void UpdateLocks()
    {
        var tabBusy = Apps.IsBusy || Themes.IsBusy;
        FormatPage.IsLocked = Games.IsUsingDrive || Client.IsRunning || Settings.IsOrganizing || tabBusy;
        Games.LockedText = FormatPage.IsBusy ? null
            : Client.IsRunning ? Strings.Games_WaitForClient
            : Client.HoldsStick ? Strings.Drive_InUseByClient
            : Settings.IsOrganizing ? Strings.Games_WaitForLibrary
            : tabBusy ? Strings.Games_WaitForPanel
            : null;
        Games.IsLocked = FormatPage.IsBusy || Client.IsRunning || Client.HoldsStick || Settings.IsOrganizing || tabBusy;
        Client.IsLocked = Games.IsUsingDrive || FormatPage.IsBusy || Settings.IsOrganizing || tabBusy;
        // The same phrases as the Jogos tab, plus the wait for a copy or a panel action there.
        var why = FormatPage.IsBusy ? null
            : Client.IsRunning ? Strings.Games_WaitForClient
            : Client.HoldsStick ? Strings.Drive_InUseByClient
            : Settings.IsOrganizing ? Strings.Games_WaitForLibrary
            : Games.IsUsingDrive ? Strings.Games_WaitForPanel
            : null;
        var locked = Games.IsUsingDrive || FormatPage.IsBusy || Client.IsRunning || Client.HoldsStick || Settings.IsOrganizing;
        Apps.LockedText = why ?? (Themes.IsBusy ? Strings.Games_WaitForPanel : null);
        Apps.IsLocked = locked || Themes.IsBusy;
        Themes.LockedText = why ?? (Apps.IsBusy ? Strings.Games_WaitForPanel : null);
        Themes.IsLocked = locked || Apps.IsBusy;
        // The drive cannot change while games are copied or ISOs are read (Prepare reads the chosen drive), nor while a
        // panel action writes on it (a reread would clean the .part art being downloaded), nor while the update job
        // works on the stick or holds it (step 2 on: the reading of step 1 would go stale).
        Drive.IsLocked = Games.IsAdding || Games.IsPreparing || Games.IsPanelBusy || FormatPage.IsBusy || Client.IsRunning
            || Client.HoldsStick || tabBusy;
        Drive.LockedText = Client.HoldsStick ? Strings.Drive_InUseByClient : null;
        OnPropertyChanged(nameof(FormatLockNotice));
        // Last, with every lock already right: each of these takes the stick again and updates them.
        if (Apps is { ReadWaits: true, IsLocked: false }) Forget(Apps.ReadWaitingAsync());
        if (Themes is { ReadWaits: true, IsLocked: false }) Forget(Themes.ReadWaitingAsync());
    }
}
