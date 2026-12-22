using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;
using static PS2Kit.App.Tests.Fakes.ClientSample;

namespace PS2Kit.App.Tests;

/// <summary>
/// The real controls of the "Atualizar pendrive" and "Configurações" screens with fake disks, in a message-only
/// window: nothing appears on the desktop and no disk, drive or network of this PC is read.
/// </summary>
/// <summary>Runs only when the folder for the images is named in PS2KIT_RENDER_DIR (run it by hand to look at the screens).</summary>
public sealed class RenderTheoryAttribute : TheoryAttribute
{
    public const string Variable = "PS2KIT_RENDER_DIR";

    public RenderTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Só roda a pedido, com {Variable}=<pasta>: desenha cada passo em imagens PNG nessa pasta.";
    }
}

public sealed class ClientViewTests
{
    private const string LibraryFolder = @"C:\acervo-de-teste";

    private readonly FakeClientBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDialogs _dialogs = new();

    private static readonly InstalledGame Ffx = Iso("SLUS_203.12", "Final Fantasy X", 2 * Gib);
    private static readonly InstalledGame Gow = Iso("SCUS_973.99", "God of War", 3 * Gib);
    private static readonly InstalledGame Gt = Ul("SCES_500.00", "Gran Turismo", Gib);
    private static readonly LibraryGame GodHand =
        new(Path.Combine(LibraryFolder, "God Hand (USA).iso"), "God Hand (USA)", 4 * Gib, DateTime.UtcNow, new GameCode("SLUS_212.60"), DiscMedia.DVD, null);
    private static readonly BackupDrive Dados = new(@"D:\", "Dados", 200 * Gib, null);
    private static readonly BackupDrive SameStick = new(Root, "PS2", 30 * Gib, BackupDrivePolicy.SameStickText);

    private static DiskChoice Disk() => new(FakeFormat.Disk(4, volumes: FakeFormat.Volume(Root)), _ => DriveType.Removable);

    private ClientViewModel NewVm() => new(_backend, _art, _dialogs);

    private async Task<ClientViewModel> OpenAsync(ExamResult? exam = null, params InstalledGame[] games)
    {
        _backend.Reading = Reading(games.Length > 0 ? games : [Ffx, Gow, Gt], exam);
        _backend.Disk = new StickDisk(Disk(), null);
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = [GodHand];
        _backend.BackupDrives = [SameStick, Dados];
        var vm = NewVm();
        await vm.SetDriveAsync(Target());
        return vm;
    }

    /// <summary>Goes from step 1 to step 4 with one library game marked.</summary>
    private async Task<ClientViewModel> AtReviewAsync(ClientMode mode, ExamResult? exam = null)
    {
        var vm = await OpenAsync(exam);
        await vm.NextCommand.ExecuteAsync(null);
        if (vm.Step == ClientStep.Fix) await vm.NextCommand.ExecuteAsync(null);
        vm.Mode = mode;
        vm.Results.Single().IsChosen = true;
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Review, vm.Step);
        return vm;
    }

    private static ExamResult RichExam()
    {
        var copyA = Iso("SCES_555.55", "Gran Turismo 4", Gib, "SCES_555.55.Gran Turismo 4.iso");
        var copyB = Iso("SCES_555.55", "Gran Turismo 4", Gib, "Gran Turismo 4 (cópia).iso");
        return Exam(
            names: [Fix(Ffx, "Final Fantasy X Internacional")],
            art: [Gap(Gow)],
            duplicates: [new DuplicateGroup(new GameCode("SCES_555.55"), [copyA, copyB], true)],
            strays: [new StrayEntry("lixo.tmp", 1234, false, "Não é jogo nem arquivo do OPL.")],
            folders: [new OplFolder("VMC", 8 * 1024 * 1024, 2)]);
    }

    private static FrameworkElement Show(FrameworkElement view)
    {
        Ui.Host(view);
        return view;
    }

    private static async Task<T> HostAsync<T>(T view) where T : FrameworkElement
    {
        Show(view);
        await Ui.Settle();
        return view;
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject root) => Ui.All<TextBlock>(root).Where(t => t.IsVisible);

    private static Button ButtonOf(DependencyObject root, string text) =>
        Ui.All<Button>(root).Single(b => Equals(b.Content, text) && b.IsVisible);

    /// <summary>The program's window content (never shown), with the main view model, as the Formatar tests build it.</summary>
    private async Task<(MainViewModel Main, FrameworkElement Content)> MainAsync(ClientViewModel client, SettingsViewModel? settings = null,
        int width = 1084, int height = 661)
    {
        var drives = new FakeDriveService();
        var games = new GamesViewModel(new FakeGamesBackend(), new FakeArtService(), drives, _dialogs);
        var format = FakeFormat.Screen(_dialogs, new FakeDiskCatalog(), new FakeFormatClient());
        var main = new MainViewModel(new DriveViewModel(drives, _dialogs), games, format, client, settings ?? new SettingsViewModel(_backend, _dialogs), Ui.Apps(), Ui.Themes());
        var window = new MainWindow { DataContext = main }; // never shown: only its content is used
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        content.DataContext = main;
        foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
        Ui.Host(content, width, height);
        await Ui.Settle();
        return (main, content);
    }

    // ---- the first tests of the brief ----

    [Fact]
    public void Client_screen_shows_the_four_steps_and_marks_the_current() => Ui.Run(async () =>
    {
        var vm = await OpenAsync();
        var view = await HostAsync(new ClientView { DataContext = vm });

        List<FrameworkElement> Steps() => Ui.All<FrameworkElement>(view).Where(e => AutomationProperties.GetAutomationId(e) == "StepItem").ToList();

        Assert.Equal(
            ["1 Ler o pendrive", "2 Arrumar, nada para arrumar", "3 Escolher os jogos", "4 Conferir e fazer"],   // this stick has nothing to fix
            Steps().Select(AutomationProperties.GetName));
        Assert.DoesNotContain(Steps(), s => AutomationProperties.GetName(s).StartsWith('5'));
        Assert.Contains(Texts(view), t => t.Text == "Passo 1 de 4");
        foreach (var name in new[] { "Ler o pendrive", "Arrumar", "Escolher os jogos", "Conferir e fazer" })
            Assert.Contains(Texts(view), t => t.Text == name);

        // Only the first is marked (by its status for screen readers and by the colour of its number).
        var current = Assert.Single(Steps(), s => AutomationProperties.GetItemStatus(s) == Strings.Client_StepCurrent);
        Assert.Equal("1 Ler o pendrive", AutomationProperties.GetName(current));
        var accent = ((SolidColorBrush)Application.Current.Resources["BrushAccent"]).Color;
        Assert.Equal(accent, ((SolidColorBrush)((Border)current).Background).Color);
        Assert.All(Steps().Where(s => s != current), s => Assert.NotEqual(accent, ((SolidColorBrush)((Border)s).Background).Color));

        // Going on moves the mark: no fixes were found, so the next step is the third.
        await vm.NextCommand.ExecuteAsync(null);
        await Ui.Settle();
        current = Assert.Single(Steps(), s => AutomationProperties.GetItemStatus(s) == Strings.Client_StepCurrent);
        Assert.Equal("3 Escolher os jogos", AutomationProperties.GetName(current));
        Assert.Contains(Texts(view), t => t.Text == "Passo 3 de 4");
        Assert.Equal(accent, ((SolidColorBrush)((Border)current).Background).Color);
    });

    [Fact]
    public void Keep_some_review_shows_the_dont_swap_warning_and_letter_box() => Ui.Run(async () =>
    {
        var vm = await AtReviewAsync(ClientMode.KeepSome);
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.Contains(Texts(view), t => t.Text == Strings.Format_DontSwap);
        Assert.Contains(Texts(view), t => t.Text == string.Format(Format.Culture, Strings.Format_Instruction, vm.StickDisk!.ConfirmText));
        var box = Ui.All<TextBox>(view).Single(b => b.IsVisible && b.MaxLength == 10);
        var start = ButtonOf(view, Strings.Client_Start);
        Assert.False(start.IsEnabled);          // the letter is not typed yet
        Assert.False(start.IsDefault);          // Enter must never format

        box.Text = vm.StickDisk!.ConfirmText.TrimEnd(':');   // what the technician types, as "E"
        await Ui.Settle();
        Assert.Equal(box.Text, vm.Typed);
        Assert.True(start.IsEnabled);
        Assert.NotNull(vm.SelectedBackup);
    });

    [Fact]
    public void Review_ShowsBlocks() => Ui.Run(async () =>
    {
        var vm = await AtReviewAsync(ClientMode.AddOnly);
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.Contains(Ui.All<ItemsControl>(view), c => c.IsVisible && ReferenceEquals(c.ItemsSource, vm.ReviewBlocks));
        foreach (var title in new[] { "ENTRA", "FICA", "ESPAÇO", "FORMATO DO NOME", "O QUE SERÁ FEITO" })
            Assert.Contains(Texts(view), t => t.Text == title);
        Assert.DoesNotContain(Texts(view), t => t.Text == Strings.Client_ProfileLabel);
    });

    [Fact]
    public void Review_ShowsOneSpaceBar() => Ui.Run(async () =>
    {
        var vm = await AtReviewAsync(ClientMode.KeepSome);
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.True(vm.ReviewBlocks.Count > 3);
        Assert.Single(Ui.All<SpaceBarView>(view), s => s.IsVisible);
    });

    [Fact]
    public void Add_only_review_has_no_confirmation_block() => Ui.Run(async () =>
    {
        var vm = await AtReviewAsync(ClientMode.AddOnly);
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.DoesNotContain(Texts(view), t => t.Text == Strings.Format_DontSwap);
        Assert.DoesNotContain(Ui.All<TextBox>(view), b => b.IsVisible && b.MaxLength == 10);
        Assert.DoesNotContain(Texts(view), t => t.Text.StartsWith("Formatar"));
        Assert.True(ButtonOf(view, Strings.Client_Start).IsEnabled);
    });

    [Fact]
    public void Double_click_on_art_row_opens_the_picker() => Ui.Run(async () =>
    {
        var vm = await OpenAsync(RichExam());
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Fix, vm.Step);
        var view = await HostAsync(new ClientView { DataContext = vm });

        var row = Ui.All<ListBoxItem>(view).Single(i => i.DataContext is ArtRow);
        Assert.Empty(_dialogs.OpenedPickers);
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = Control.MouseDoubleClickEvent,
            Source = row,
        });

        var picker = Assert.Single(_dialogs.OpenedPickers);
        Assert.Equal("God of War · SCUS_973.99", picker.Heading);
    });

    [Fact]
    public void Settings_screen_shows_the_library_folder() => Ui.Run(async () =>
    {
        _backend.Settings = new AppSettings(null);
        var vm = new SettingsViewModel(_backend, _dialogs);
        var view = await HostAsync(new SettingsView { DataContext = vm });

        Assert.Contains(Texts(view), t => t.Text == Strings.Settings_Title);
        Assert.Contains(Texts(view), t => t.Text == Strings.Settings_LibraryNone);

        _dialogs.Folders.Enqueue(LibraryFolder);
        ((IInvokeProvider)new ButtonAutomationPeer(ButtonOf(view, Strings.Settings_Choose))).Invoke();
        await Ui.Settle();

        Assert.Contains(Texts(view), t => t.Text == LibraryFolder);
        Assert.DoesNotContain(Texts(view), t => t.Text == Strings.Settings_LibraryNone);
        Assert.Equal(LibraryFolder, _backend.Saved.Single().LibraryFolder);
    });

    [Fact]
    public void Menu_has_client_and_settings_entries() => Ui.Run(async () =>
    {
        var client = await OpenAsync();
        var (main, content) = await MainAsync(client);

        var entries = Ui.All<RadioButton>(content).Where(r => r.GroupName == "Nav").Select(r => r.Content as string).OfType<string>().ToList();
        Assert.Equal(["Atualizar pendrive", "Jogos", "Apps", "Temas", "Formatar", "Configurações"], entries);

        Ui.All<RadioButton>(content).Single(r => Equals(r.Content, "Jogos")).IsChecked = true;
        await Ui.Settle();
        Assert.Same(main.Games, main.CurrentPage);
        Ui.All<RadioButton>(content).Single(r => Equals(r.Content, "Atualizar pendrive")).IsChecked = true;
        await Ui.Settle();
        Assert.Same(main.Client, main.CurrentPage);
        Assert.Single(Ui.All<ClientView>(content));

        Ui.All<RadioButton>(content).Single(r => Equals(r.Content, "Configurações")).IsChecked = true;
        await Ui.Settle();
        Assert.Same(main.Settings, main.CurrentPage);
        Assert.Single(Ui.All<SettingsView>(content));
        Assert.Empty(Ui.All<ClientView>(content));
    });

    // ---- more of the screen ----

    [Fact]
    public void Ps1_games_show_their_tag_and_the_filter_only_with_a_ps1_folder() => Ui.Run(async () =>
    {
        var vm = await OpenAsync();
        await vm.NextCommand.ExecuteAsync(null);   // choose, no PS1 folder
        var view = await HostAsync(new ClientView { DataContext = vm });
        FrameworkElement Filter() => Ui.All<FrameworkElement>(view).Single(e => AutomationProperties.GetAutomationId(e) == "LibraryFilter");
        Assert.False(Filter().IsVisible);
        Assert.Contains(Texts(view), t => t.Text == "God Hand (USA)");
        Assert.DoesNotContain(Texts(view), t => t.Text == "PS2");   // no PS1 folder: the list looks as before

        var ps1Disc = new Core.Ps1.Ps1Disc(1, Core.Ps1.Ps1SourceKind.Cue, @"C:\ps1\Crash Bandicoot (USA).cue", 300 * 1024 * 1024, DateTime.UtcNow);
        _backend.Ps1Library = [new Core.Ps1.Ps1Game(ps1Disc.Path, "Crash Bandicoot (USA)", "Crash Bandicoot", [ps1Disc], new GameCode("SCUS_949.00"), null)];
        _backend.Settings = new AppSettings(LibraryFolder, @"C:\ps1");
        await vm.LibraryChangedAsync();
        await Ui.Settle();

        Assert.True(Filter().IsVisible);
        Assert.Contains(Texts(view), t => t.Text == "PS1");
        Assert.Contains(Texts(view), t => t.Text == "PS2");
        Assert.Contains(Texts(view), t => t.Text == "1 disco");
        Assert.Contains(Texts(view), t => t.Text == "Crash Bandicoot (USA)");
    });

    [Fact]
    public void Result_shows_the_ps1_help_only_when_ps1_games_went_in() => Ui.Run(async () =>
    {
        _backend.Outcome = new JobOutcome.Finished(new JobReport([Ffx], [], [], [], null) { Ps1Added = ["Crash Bandicoot"], Ps1NeedsMemoryCardCopy = true });
        var vm = await AtReviewAsync(ClientMode.AddOnly);
        await vm.StartCommand.ExecuteAsync(null);
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.Contains(Texts(view), t => t.Text == Strings.Client_Ps1HelpTitle);
        Assert.Contains(Texts(view), t => t.Text == Strings.Client_Ps1HelpExFat);

        await vm.NewJobCommand.ExecuteAsync(null);
        await Ui.Settle();
        Assert.DoesNotContain(Texts(view), t => t.Text == Strings.Client_Ps1HelpTitle);
    });

    [Fact]
    public void Library_can_be_enlarged_keeping_the_search_the_marked_games_and_the_space_bar() => Ui.Run(async () =>
    {
        var vm = await OpenAsync(RichExam());
        await vm.NextCommand.ExecuteAsync(null);   // fix
        await vm.NextCommand.ExecuteAsync(null);   // choose
        var view = await HostAsync(new ClientView { DataContext = vm });
        FrameworkElement Part(string id) => Ui.All<FrameworkElement>(view).Single(e => AutomationProperties.GetAutomationId(e) == id);
        var search = Ui.All<TextBox>(view).Single(t => t.Name == "SearchBox");

        // The faint hint shows in the empty box and leaves as soon as something is typed.
        Assert.True(Part("SearchHint").IsVisible);
        Assert.Equal(Strings.Client_LibrarySearchHint, ((TextBlock)Part("SearchHint")).Text);
        search.Text = "god";
        await Ui.Settle();
        Assert.Equal("god", vm.Query);
        Assert.False(Part("SearchHint").IsVisible);
        search.Text = "";
        await Ui.Settle();
        Assert.True(Part("SearchHint").IsVisible);

        var narrow = Part("LibraryColumn").ActualWidth;
        var button = (Button)Part("LibraryExpand");
        Assert.Equal(Strings.Client_LibraryExpand, button.Content);
        button.Command.Execute(null);
        await Ui.Settle();

        Assert.True(vm.LibraryExpanded);
        Assert.Equal(Strings.Client_LibraryShrink, button.Content);
        Assert.False(Part("OnStickColumn").IsVisible);
        Assert.False(Part("ModeChoice").IsVisible);
        Assert.True(Part("LibraryColumn").ActualWidth > narrow * 1.8, "A coluna do acervo não ocupou a largura toda.");
        Assert.True(search.IsVisible);
        Assert.True(Ui.All<Expander>(view).Single(e => AutomationProperties.GetAutomationId(e) == "MarkedList").IsVisible);
        Assert.True(Ui.All<SpaceBarView>(view).Single().IsVisible);
        Assert.Contains(Texts(view), t => t.Text == vm.ChooseSummaryText && t.IsVisible);

        button.Command.Execute(null);
        await Ui.Settle();
        Assert.False(vm.LibraryExpanded);
        Assert.True(Part("OnStickColumn").IsVisible);
        Assert.True(Part("ModeChoice").IsVisible);
    });

    [Fact]
    public void Leaving_the_choose_step_brings_the_library_back_to_normal() => Ui.Run(async () =>
    {
        var vm = await OpenAsync();
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, vm.Step);
        vm.LibraryExpanded = true;
        vm.BackCommand.Execute(null);
        Assert.NotEqual(ClientStep.Choose, vm.Step);
        Assert.False(vm.LibraryExpanded);
    });

    [Fact]
    public void Choose_step_has_both_columns_the_mode_on_top_and_the_space_bar() => Ui.Run(async () =>
    {
        var vm = await OpenAsync(RichExam());
        await vm.NextCommand.ExecuteAsync(null);   // fix
        await vm.NextCommand.ExecuteAsync(null);   // choose
        Assert.Equal(ClientStep.Choose, vm.Step);
        var view = await HostAsync(new ClientView { DataContext = vm });

        FrameworkElement Part(string id) => Ui.All<FrameworkElement>(view).Single(e => AutomationProperties.GetAutomationId(e) == id);
        Assert.True(Part("OnStickColumn").IsVisible);
        Assert.True(Part("LibraryColumn").IsVisible);
        Assert.True(BoundsIn(Part("OnStickColumn"), view).Right <= BoundsIn(Part("LibraryColumn"), view).Left + 1, "As colunas não estão lado a lado.");
        Assert.Contains(Texts(view), t => t.Text == vm.OnStickTitle);
        Assert.Contains(Texts(view), t => t.Text == Strings.Client_ChooseLibrary);

        // The space bar is always on the screen, outside the part that scrolls.
        var bar = Ui.All<SpaceBarView>(view).Single();
        Assert.Equal(Visibility.Visible, bar.Visibility);
        Assert.True(bar.IsVisible);
        Assert.DoesNotContain(Ui.All<ScrollViewer>(view), sv => Ui.All<SpaceBarView>(sv).Any());
        Assert.Contains(Texts(view), t => t.Text == vm.ChooseSummaryText);

        // No mode yet: no boxes on the left, and the profile is not offered.
        Assert.DoesNotContain(Ui.All<CheckBox>(view), c => c.DataContext is KeepRow && c.IsVisible);
        Assert.DoesNotContain(Ui.All<ComboBox>(view), c => c.IsVisible && c.ItemsSource == vm.Profiles);

        Ui.All<RadioButton>(view).Single(r => r.IsVisible && AutomationProperties.GetName(r) == Strings.Client_ModeAdd).IsChecked = true;
        await Ui.Settle();
        Assert.Equal(ClientMode.AddOnly, vm.Mode);
        Assert.DoesNotContain(Ui.All<CheckBox>(view), c => c.DataContext is KeepRow && c.IsVisible);
        Assert.Contains(Texts(view), t => t.Text == vm.Keep[0].Name);   // the list only shows what stays
        Assert.DoesNotContain(Ui.All<ComboBox>(view), c => c.IsVisible && c.ItemsSource == vm.Profiles);

        Ui.All<RadioButton>(view).Single(r => r.IsVisible && AutomationProperties.GetName(r) == Strings.Client_ModeKeep).IsChecked = true;
        await Ui.Settle();
        Assert.Equal(ClientMode.KeepSome, vm.Mode);
        Assert.Equal(vm.Keep.Count, Ui.All<CheckBox>(view).Count(c => c.DataContext is KeepRow && c.IsVisible));
        Assert.Single(Ui.All<ComboBox>(view), c => c.IsVisible && c.ItemsSource == vm.Profiles);

        // The OPL folders and loose files sit in a closed block.
        var block = Ui.All<Expander>(view).Single(e => Equals(e.Header, Strings.Client_ChooseFoldersAndFiles));
        Assert.True(block.IsVisible);
        Assert.False(block.IsExpanded);

        var unmark = ButtonOf(view, Strings.Client_KeepUnmarkAll);
        ((IInvokeProvider)new ButtonAutomationPeer(unmark)).Invoke();
        await Ui.Settle();
        Assert.All(vm.Keep, k => Assert.False(k.Checked));

        // The marked games: a count under the library that opens their list.
        vm.Results.Single().IsChosen = true;
        await Ui.Settle();
        var marked = Ui.All<Expander>(view).Single(e => AutomationProperties.GetAutomationId(e) == "MarkedList");
        Assert.True(marked.IsVisible);
        Assert.Contains(Texts(view), t => t.Text == vm.ChosenText);
        Assert.DoesNotContain(Texts(view), t => t.Text == Strings.Client_NameClashTitle);
    });

    [Fact]
    public void Choose_step_says_why_a_game_without_code_starts_unmarked() => Ui.Run(async () =>
    {
        var noCode = Iso("SLUS_203.12", "Sem codigo", Gib, "sem.iso") with { Code = null };
        var vm = await OpenAsync(null, Gow, noCode);
        await vm.NextCommand.ExecuteAsync(null);
        var view = await HostAsync(new ClientView { DataContext = vm });

        vm.Mode = ClientMode.AddOnly;
        await Ui.Settle();
        Assert.DoesNotContain(Texts(view), t => t.Text == Strings.Client_KeepNoCode);

        vm.Mode = ClientMode.KeepSome;
        await Ui.Settle();
        Assert.Single(Texts(view), t => t.Text == Strings.Client_KeepNoCode);
        Assert.False(vm.Keep.Single(k => k.Game.Code is null).Checked);
    });

    [Fact]
    public void Choose_step_shows_the_name_clashes_with_the_suggestion() => Ui.Run(async () =>
    {
        var tekken = Iso("SLUS_209.99", "Tekken 5", Gib, "SLES_531.99.Tekken 5.iso"); // named with the code of another game
        var lib = new LibraryGame(Path.Combine(LibraryFolder, "SLES_531.99.Tekken 5.iso"), "SLES_531.99.Tekken 5", Gib, DateTime.UtcNow,
            new GameCode("SLES_531.99"), DiscMedia.DVD, null);
        var vm = await OpenAsync(null, tekken);
        _backend.Library = [lib];
        await vm.NextCommand.ExecuteAsync(null);
        vm.Mode = ClientMode.AddOnly;
        vm.Results.Single().IsChosen = true;
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.Contains(Texts(view), t => t.Text == Strings.Client_NameClashTitle);
        var box = Ui.All<TextBox>(view).Single(b => b.IsVisible && b.DataContext is EnteringNameRow);
        Assert.Equal("Tekken 5 (SLES_531.99)", box.Text);

        box.Text = "Tekken 5";
        await Ui.Settle();
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.Contains(Texts(view), t => t.Text.Contains("Já existe SLES_531.99.Tekken 5.iso neste pendrive."));
    });

    [Fact]
    public void Library_step_without_folder_offers_the_settings() => Ui.Run(async () =>
    {
        var vm = await OpenAsync();
        _backend.Settings = new AppSettings(null);
        var opened = 0;
        vm.OpenSettings = () => opened++;
        await vm.NextCommand.ExecuteAsync(null);   // choose
        vm.Mode = ClientMode.AddOnly;
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.Contains(Texts(view), t => t.Text == Strings.Client_LibraryNoFolder);
        ((IInvokeProvider)new ButtonAutomationPeer(ButtonOf(view, Strings.Client_LibraryOpenSettings))).Invoke();
        await Ui.Settle();
        Assert.Equal(1, opened);
    });

    [Fact]
    public void Result_step_has_a_new_job_button_that_starts_over_on_the_same_stick() => Ui.Run(async () =>
    {
        var vm = await AtReviewAsync(ClientMode.AddOnly);
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Result, vm.Step);
        var view = await HostAsync(new ClientView { DataContext = vm });

        var button = ButtonOf(view, Strings.Client_NewJob);
        Assert.True(button.IsEnabled);
        ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        await Ui.Settle();

        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.Equal([Root, Root], _backend.Reads);
        Assert.Empty(vm.ResultLines);
        Assert.Null(vm.Mode);
    });

    // ---- the carries of the Task 12 review ----

    [Fact]
    public async Task New_job_resets_the_screen_and_reads_the_current_stick_again()
    {
        var vm = await AtReviewAsync(ClientMode.AddOnly);
        Assert.False(vm.NewJobCommand.CanExecute(null));       // only in the result

        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Result, vm.Step);
        Assert.NotEmpty(vm.ResultLines);
        Assert.True(vm.NewJobCommand.CanExecute(null));

        _backend.Reading = Reading([Ffx], Exam());              // the stick changed meanwhile
        await vm.NewJobCommand.ExecuteAsync(null);

        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.Equal([Root, Root], _backend.Reads);
        Assert.Single(vm.Keep);
        Assert.Empty(vm.ResultLines);
        Assert.Null(vm.JobMessage);
        Assert.Null(vm.Plan);
        Assert.False(vm.NewJobCommand.CanExecute(null));
    }

    [Fact]
    public async Task Startup_never_crashes_on_an_unexpected_failure()
    {
        Exception? reported = null;
        await App.RunStartupAsync(() => throw new InvalidOperationException("falhou"), e => reported = e);
        Assert.Equal("falhou", reported?.Message);

        var calls = 0;
        await App.RunStartupAsync(() => { calls++; return Task.CompletedTask; }, e => reported = e);
        Assert.Equal(1, calls);
        Assert.Equal("falhou", reported?.Message);   // untouched: nothing new to report
    }

    [Fact]
    public void While_the_client_job_runs_the_drive_list_is_off_and_jogos_says_why() => Ui.Run(async () =>
    {
        var client = await AtReviewAsync(ClientMode.AddOnly);
        var (main, content) = await MainAsync(client);
        Assert.True(Ui.All<ComboBox>(content).Single(l => l.DataContext is DriveViewModel).IsEnabled);

        _backend.JobGate = new TaskCompletionSource();
        var run = client.StartCommand.ExecuteAsync(null);
        await Ui.Settle();
        Assert.True(client.IsRunning);
        Assert.True(main.Drive.IsLocked);
        Assert.False(Ui.All<ComboBox>(content).Single(l => l.DataContext is DriveViewModel).IsEnabled);
        Assert.DoesNotContain(Texts(content), t => t.Text == Strings.Main_ClientNotice);   // the update screen tells for itself

        main.ShowGames.Execute(null);
        await Ui.Settle();
        Assert.Contains(Texts(content), t => t.Text == Strings.Main_ClientNotice);   // on top, where the drive is
        Assert.Contains(Texts(content), t => t.Text == Strings.Games_WaitForClient);
        Assert.False(ButtonOf(content, "Escolher pasta…").IsEnabled);

        _backend.JobGate.SetResult();
        await run;
        await main.GamesRefresh;
        await Ui.Settle();
        Assert.False(main.Drive.IsLocked);
        Assert.DoesNotContain(Texts(content), t => t.Text == Strings.Games_WaitForClient);
        main.ShowClient.Execute(null);
        await Ui.Settle();
        Assert.True(Ui.All<ComboBox>(content).Single(l => l.DataContext is DriveViewModel).IsEnabled);
    });

    [Fact]
    public void Running_step_shows_the_progress_and_the_warning_and_cancel() => Ui.Run(async () =>
    {
        var vm = await AtReviewAsync(ClientMode.AddOnly);
        _backend.JobGate = new TaskCompletionSource();
        _backend.ProgressToReport = new JobProgress(JobStage.AddingNew, "Copiando God Hand", 40);
        var view = await HostAsync(new ClientView { DataContext = vm });
        var run = vm.StartCommand.ExecuteAsync(null);
        await Waiting.Until(() => vm.StageText == "Copiando God Hand"); // reported from another thread
        await Ui.Settle();

        Assert.Equal(ClientStep.Running, vm.Step);
        Assert.Contains(Texts(view), t => t.Text == "Copiando God Hand");
        Assert.Contains(Texts(view), t => t.Text == Strings.Format_DontUnplug);
        Assert.Contains(Ui.All<ProgressBar>(view), p => p.IsVisible && p.Value == 40);
        Assert.True(ButtonOf(view, Strings.Client_Cancel).IsEnabled);
        Assert.DoesNotContain(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, Strings.Client_Back));

        _backend.JobGate.SetResult();
        await run;
    });

    [Fact]
    public void An_unreadable_job_shows_its_warning_banner_on_top() => Ui.Run(async () =>
    {
        _backend.Unreadable = new UnreadableJob(@"C:\dados\trabalho-pendrive.ilegivel.json", [@"D:\PS2 Kit - backups\x"]);
        var vm = NewVm();
        await vm.CheckPendingAsync();
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.Contains(Texts(view), t => t.Text == vm.UnreadableJobText && t.IsVisible);
    });

    [Fact]
    public void A_half_done_job_hides_the_steps_and_offers_continue_backup_and_discard() => Ui.Run(async () =>
    {
        var review = await AtReviewAsync(ClientMode.KeepSome);
        _backend.Pending = new JobState("job-1", review.Plan!, JobStage.BackupVerified, Root, DateTime.UtcNow) { BackupFolder = @"D:\PS2 Kit - backups\x" };
        var vm = NewVm();
        await vm.SetDriveAsync(Target());
        await vm.CheckPendingAsync();
        var view = await HostAsync(new ClientView { DataContext = vm });

        Assert.Contains(Texts(view), t => t.Text == vm.PendingText);
        Assert.DoesNotContain(Ui.All<FrameworkElement>(view), e => AutomationProperties.GetAutomationId(e) == "StepItem" && e.IsVisible);
        Assert.True(ButtonOf(view, Strings.Client_Continue).IsEnabled);
        Assert.True(ButtonOf(view, Strings.Client_ShowBackup).IsEnabled);
        Assert.True(ButtonOf(view, Strings.Client_Discard).IsEnabled);

        // The job waits for a formatting: "Formatar de novo" has the same confirmation block as the Formatar screen.
        Assert.Contains(Texts(view), t => t.Text == Strings.Format_DontSwap);
        var format = ButtonOf(view, Strings.Client_FormatAgain);
        Assert.False(format.IsEnabled);
        Assert.False(format.IsDefault);
        Ui.All<TextBox>(view).Single(b => b.IsVisible && b.MaxLength == 10).Text = vm.StickDisk!.ConfirmText.TrimEnd(':');
        await Ui.Settle();
        Assert.True(format.IsEnabled);

        ((IInvokeProvider)new ButtonAutomationPeer(ButtonOf(view, Strings.Client_ShowBackup))).Invoke();
        await Ui.Settle();
        Assert.Equal([@"D:\PS2 Kit - backups\x"], _dialogs.OpenedFolders);
    });

    [Fact]
    public void Cleanup_dialog_lists_the_backups_unchecked_and_never_defaults_to_deleting() => Ui.Run(async () =>
    {
        BackupEntry Entry(string id, long size) => new(id, @"D:\PS2 Kit - backups\" + id, new DateTime(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc), "PS2", 3, size);
        var vm = new BackupCleanupViewModel([Entry("a", 2 * Gib), Entry("b", Gib)]);
        var dialog = new BackupCleanupDialog { DataContext = vm };
        var content = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        content.DataContext = vm;
        foreach (var key in dialog.Resources.Keys) content.Resources[key] = dialog.Resources[key];
        Show(content);
        await Ui.Settle();

        Assert.Contains(Texts(content), t => t.Text == vm.HeaderText);
        var boxes = Ui.All<CheckBox>(content).Where(c => c.DataContext is BackupCleanupRow).ToList();
        Assert.Equal(2, boxes.Count);
        Assert.All(boxes, b => Assert.False(b.IsChecked));
        Assert.Contains(Texts(content), t => t.Text == vm.Rows[0].Text);

        boxes[1].IsChecked = true;
        Assert.Equal("b", Assert.Single(vm.Chosen).Id);

        Assert.True(ButtonOf(content, Strings.Client_CleanupLater).IsCancel);
        var delete = ButtonOf(content, Strings.Client_CleanupDelete);
        Assert.False(delete.IsDefault);
        Assert.All(Ui.All<Button>(content), b => Assert.False(b.IsDefault));
    });

    // ---- look: bounds in the normal suite, then every step drawn to images on request ----

    private static Rect BoundsIn(FrameworkElement element, FrameworkElement ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    [Fact]
    public void At_the_minimum_size_step_4_keep_some_shows_the_button_the_confirmation_and_the_chosen_backup() => Ui.Run(async () =>
    {
        var vm = await AtReviewAsync(ClientMode.KeepSome);
        var (main, content) = await MainAsync(vm, width: 1084, height: 661);
        main.CurrentPage = main.Client;
        await Ui.Settle();
        var view = Ui.All<ClientView>(content).Single();
        await Ui.Settle();
        content.UpdateLayout();

        var viewport = Ui.All<ScrollViewer>(view).Single(s => s.IsVisible && s.ViewportHeight > 0 && Ui.All<TextBlock>(s).Any(t => t.Text == Strings.Client_ReviewTitle));
        var port = BoundsIn(viewport, content);
        void Inside(string what, FrameworkElement e)
        {
            Assert.True(e.IsVisible, what + " não está visível.");
            var b = BoundsIn(e, content);
            Assert.True(b.Left >= port.Left - 1 && b.Right <= port.Right + 1 && b.Top >= port.Top - 1 && b.Bottom <= port.Bottom + 1,
                $"{what} fica fora da área visível: {b} em {port}.");
        }

        Inside("A caixa de confirmação", Ui.All<TextBox>(view).Single(t => t.IsVisible && t.MaxLength == 10));
        Inside("O aviso de não trocar o pendrive", Ui.All<TextBlock>(view).Single(t => t.IsVisible && t.Text == Strings.Format_DontSwap));
        var card = Ui.All<Border>(view).Last(b => b.IsVisible && b.Style == (Style)Application.Current.Resources["Card"] && Ui.All<TextBox>(b).Any(t => t.MaxLength == 10));
        Inside("O cartão de confirmação", card);
        // The backup choice is a control under the blocks: the page scrolls to it, and then it is whole in view.
        var row = Ui.All<ListBoxItem>(view).Single(i => i.IsSelected && i.DataContext is BackupDrive);
        row.BringIntoView();
        await Ui.Settle();
        content.UpdateLayout();
        Inside("A unidade de backup escolhida", row);

        var start = ButtonOf(view, Strings.Client_Start);
        var whole = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        Assert.True(whole.Contains(BoundsIn(start, content)), "O botão Começar fica fora da janela.");
    });

    [Fact]
    public void At_the_minimum_size_step_3_shows_the_columns_the_space_bar_and_continue() => Ui.Run(async () =>
    {
        var vm = await OpenAsync(RichExam());
        await vm.NextCommand.ExecuteAsync(null);   // fix
        await vm.NextCommand.ExecuteAsync(null);   // choose
        vm.Mode = ClientMode.KeepSome;
        vm.Results.Single().IsChosen = true;
        var (main, content) = await MainAsync(vm, width: 1084, height: 661);
        main.CurrentPage = main.Client;
        await Ui.Settle();
        var view = Ui.All<ClientView>(content).Single();
        content.UpdateLayout();

        var whole = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        void Inside(string what, FrameworkElement e)
        {
            Assert.True(e.IsVisible, what + " não está visível.");
            var b = BoundsIn(e, content);
            Assert.True(b.Height > 0 && whole.Contains(b), $"{what} fica fora da janela: {b} em {whole}.");
        }

        Inside("A barra de espaço", Ui.All<SpaceBarView>(view).Single());
        Inside("O botão Continuar", ButtonOf(view, Strings.Client_Next));
        var library = Ui.All<FrameworkElement>(view).Single(e => AutomationProperties.GetAutomationId(e) == "LibraryColumn");
        Inside("A coluna do acervo", library);
        Assert.True(library.ActualHeight >= 150, "A coluna do acervo ficou baixa demais.");
        Inside("A primeira linha do acervo", Ui.All<ListBoxItem>(view).First(i => i.DataContext is LibraryRow));
    });

    public static TheoryData<string, int, int> Sizes => new()
    {
        { "normal", 1224, 781 },    // the window's 1240 x 820 without its frame
        { "minimo", 1084, 661 },    // the window's minimum 1100 x 700 without its frame
    };

    [RenderTheory]
    [Trait("Category", "Render")]
    [MemberData(nameof(Sizes))]
    public void Every_step_and_the_settings_render_to_an_image(string size, int width, int height) => Ui.Run(async () =>
    {
        var folder = Environment.GetEnvironmentVariable(RenderTheoryAttribute.Variable)!;
        Directory.CreateDirectory(folder);
        var written = new List<string>();

        async Task Draw(string name, ClientViewModel client, SettingsViewModel? settings = null, Action<MainViewModel>? page = null)
        {
            var (main, content) = await MainAsync(client, settings, width, height);
            if (page is not null) page(main); else main.CurrentPage = main.Client;
            await Ui.Settle();
            content.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content);
            var path = Path.Combine(folder, $"{name}-{size}.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            await using (var file = File.Create(path)) encoder.Save(file);
            written.Add(path);

            // Not a blank picture: the page has more than one colour in it.
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            var colours = new HashSet<int>();
            for (var i = 0; i < pixels.Length && colours.Count < 8; i += 4 * 97) colours.Add(BitConverter.ToInt32(pixels, i));
            Assert.True(colours.Count >= 4, $"{name}: a imagem está em branco.");
        }

        var rich = await OpenAsync(RichExam());
        await Draw("1-ler", rich);
        await rich.NextCommand.ExecuteAsync(null);
        await Draw("2-arrumar", rich);
        rich.FixAllCommand.Execute(null);
        await rich.NextCommand.ExecuteAsync(null);
        await Draw("3-escolher-vazio", rich);
        rich.Mode = ClientMode.KeepSome;
        await Draw("3-escolher-manter", rich);
        rich.Results.Single().IsChosen = true;
        await Draw("3-escolher-marcado", rich);
        rich.LibraryExpanded = true;
        await Draw("3-escolher-ampliado", rich);
        rich.LibraryExpanded = false;
        await rich.NextCommand.ExecuteAsync(null);
        await Draw("4-conferir-manter", rich);
        rich.Typed = rich.StickDisk!.ConfirmText.TrimEnd(':');
        await Draw("4-conferir-manter-pronto", rich);

        var add = await AtReviewAsync(ClientMode.AddOnly);
        await Draw("4-conferir-adicionar", add);

        var running = await AtReviewAsync(ClientMode.AddOnly);
        _backend.JobGate = new TaskCompletionSource();
        _backend.ProgressToReport = new JobProgress(JobStage.AddingNew, "Copiando God Hand (USA)", 42);
        var run = running.StartCommand.ExecuteAsync(null);
        await Waiting.Until(() => running.StageText == "Copiando God Hand (USA)"); // reported from another thread
        await Ui.Settle();
        await Draw("6-andamento", running);
        _backend.JobGate.SetResult();
        await run;

        _backend.ProgressToReport = null;
        _backend.JobGate = null;
        var done = await AtReviewAsync(ClientMode.AddOnly);
        _backend.Outcome = new JobOutcome.Finished(new JobReport([Ffx, Gow, Gt], ["God of War"], [new ItemFailure("Tekken 5", "Não coube no pendrive.")],
            ["Final Fantasy X"], @"D:\PS2 Kit - backups\2026-12-04 10-00 PS2"));
        await done.StartCommand.ExecuteAsync(null);
        await Draw("7-resultado", done);

        var review = await AtReviewAsync(ClientMode.KeepSome);
        _backend.Pending = new JobState("job-1", review.Plan!, JobStage.BackupVerified, Root, DateTime.UtcNow) { BackupFolder = @"D:\PS2 Kit - backups\x" };
        var pending = NewVm();
        await pending.SetDriveAsync(Target());
        await pending.CheckPendingAsync();
        await Draw("8-pela-metade", pending);
        _backend.Pending = null;

        var withFolder = await OpenAsync();   // the stick screens above leave the library folder set
        await Draw("9-configuracoes", withFolder, new SettingsViewModel(_backend, _dialogs), m => m.CurrentPage = m.Settings);
        _backend.Settings = new AppSettings(null);
        await Draw("9-configuracoes-vazio", withFolder, new SettingsViewModel(_backend, _dialogs), m => m.CurrentPage = m.Settings);

        // The question of the old backups, drawn on its own (it is a window of its own in the program).
        BackupEntry Entry(string id, string label, int games, long size) =>
            new(id, @"D:\PS2 Kit - backups\" + id, new DateTime(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc), label, games, size);
        var cleanup = new BackupCleanupViewModel([Entry("a", "PS2", 12, 22 * Gib), Entry("b", "JOGOS", 3, 6 * Gib), Entry("c", "HD 2", 25, 48 * Gib)]);
        cleanup.Rows[1].Checked = true;
        var dialog = new BackupCleanupDialog { DataContext = cleanup };
        var dialogContent = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        dialogContent.DataContext = cleanup;
        foreach (var key in dialog.Resources.Keys) dialogContent.Resources[key] = dialog.Resources[key];
        Ui.Host(dialogContent, 640, 440);
        await Ui.Settle();
        dialogContent.UpdateLayout();
        var shot = new RenderTargetBitmap(640, 440, 96, 96, PixelFormats.Pbgra32);
        shot.Render(dialogContent);
        var shotPath = Path.Combine(folder, $"10-limpeza-{size}.png");
        var shotEncoder = new PngBitmapEncoder();
        shotEncoder.Frames.Add(BitmapFrame.Create(shot));
        await using (var file = File.Create(shotPath)) shotEncoder.Save(file);
        written.Add(shotPath);

        Assert.All(written, p => Assert.True(new FileInfo(p).Length > 2000));
        Assert.Equal(15, written.Count);
    });
}
