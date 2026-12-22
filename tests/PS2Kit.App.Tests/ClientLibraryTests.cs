using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Settings;
using static PS2Kit.App.Tests.Fakes.ClientSample;

namespace PS2Kit.App.Tests;

/// <summary>The library side of step 3, "Escolher" (search the library, choose games), with fakes only.</summary>
public sealed class ClientLibraryTests
{
    private const string LibraryFolder = @"C:\acervo-de-teste";

    private readonly FakeClientBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDialogs _dialogs = new();

    private static LibraryGame Lib(string name, string code, long size = Gib) =>
        new(Path.Combine(LibraryFolder, name + ".iso"), name, size, DateTime.UtcNow, new GameCode(code), DiscMedia.DVD, null);

    private static readonly LibraryGame GodOfWar = Lib("God of War (BR)", "SCUS_973.99");   // same code as a game on the stick
    private static readonly LibraryGame GodHand = Lib("God Hand (USA)", "SLUS_212.60", 3 * Gib);
    private static readonly LibraryGame GodOfWar2 = Lib("God of War II (USA)", "SCUS_974.81", 4 * Gib);
    private static readonly LibraryGame Final = Lib("Final Fantasy X (USA)", "SLUS_203.99", 2 * Gib);

    private async Task<ClientViewModel> AtLibrary(params LibraryGame[] library)
    {
        _backend.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X"), Iso("SCUS_973.99", "God of War"), Ul("SLES_500.00", "Gran Turismo")]);
        _backend.Disk = new StickDisk(new DiskChoice(FakeFormat.Disk(4, volumes: FakeFormat.Volume(Root)), _ => DriveType.Removable), null);
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = library.Length > 0 ? library : [GodOfWar, GodHand, GodOfWar2, Final];
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);   // read -> choose
        vm.Mode = ClientMode.AddOnly;
        Assert.Equal(ClientStep.Choose, vm.Step);
        return vm;
    }

    private static LibraryRow Row(ClientViewModel vm, string name) => vm.Results.Single(r => r.Name == name);

    [Fact]
    public async Task A_checked_copy_is_told_on_its_row()
    {
        _backend.Redump = PS2Kit.Core.Redump.RedumpList.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            <datafile><header><name>Sony - PlayStation 2</name></header>
            <game name="Inventado"><rom name="a.iso" size="1" md5="0123456789abcdef0123456789abcdef"/></game>
            </datafile>
            """)));
        const long Dvd = 4L * 1024 * 1024 * 1024;
        _backend.CopySums =
        [
            new(GodOfWar.Path, Dvd, DateTime.UnixEpoch, "0123456789abcdef0123456789abcdef", Dvd),
            new(GodHand.Path, Dvd, DateTime.UnixEpoch, "ffffffffffffffffffffffffffffffff", Dvd),
        ];
        var vm = await AtLibrary();
        await vm.ShowCopyChecksAsync();

        Assert.Equal("Cópia igual à do disco original (Redump)", Row(vm, GodOfWar.Name).CopyText);
        Assert.True(Row(vm, GodHand.Name).CopyIsDifferent);
        Assert.Null(Row(vm, Final.Name).CopyText);
    }

    [Fact]
    public void A_ps1_game_is_equal_only_when_every_disc_is_known()
    {
        var list = PS2Kit.Core.Redump.RedumpList.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
            clrmamepro ( name "Sony - PlayStation" )
            game ( name "Jogo (Disco 1)" rom ( name "a.bin" size 10 crc 00000001 md5 0123456789abcdef0123456789abcdef ) )
            game ( name "Jogo (Disco 2)" rom ( name "b.bin" size 10 crc 00000002 md5 fedcba9876543210fedcba9876543210 ) )
            """)), PS2Kit.Core.Redump.RomListKind.Ps1);
        LibraryCopySum Sum(string md5) => new(@"Y:\a.bin", 10, DateTime.UnixEpoch, md5, 10);
        const string A = "0123456789abcdef0123456789abcdef", B = "fedcba9876543210fedcba9876543210", X = "ffffffffffffffffffffffffffffffff";

        Assert.Equal(PS2Kit.Core.Redump.RedumpVerdict.Known, ClientViewModel.Ps1Verdict(list, new Ps1CopyState("k", 2, [Sum(A), Sum(B)])));
        Assert.Null(ClientViewModel.Ps1Verdict(list, new Ps1CopyState("k", 2, [Sum(A)])));   // disc 2 not read yet
        Assert.Equal(PS2Kit.Core.Redump.RedumpVerdict.Different, ClientViewModel.Ps1Verdict(list, new Ps1CopyState("k", 2, [Sum(X)])));
        Assert.Null(ClientViewModel.Ps1Verdict(list, new Ps1CopyState("k", 0, [])));          // in a .zip or .vcd: nothing to say
    }

    [Fact]
    public async Task Without_library_folder_points_to_settings()
    {
        _backend.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]);
        _backend.Settings = new AppSettings(null);
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        var opened = 0;
        vm.OpenSettings = () => opened++;
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);
        vm.Mode = ClientMode.AddOnly;

        Assert.Equal(Strings.Client_LibraryNoFolder, vm.LibraryMessage);
        Assert.Empty(vm.Results);
        Assert.Empty(_backend.LibraryLoads);
        Assert.False(vm.CanContinue);
        vm.OpenSettings!();
        Assert.Equal(1, opened);
    }

    [Fact]
    public async Task A_missing_library_folder_shows_what_to_do()
    {
        _backend.LibraryError = new DirectoryNotFoundException("A pasta do acervo não foi encontrada. Escolha outra nas Configurações.");
        var vm = await AtLibrary();

        Assert.Equal(Strings.Client_LibraryFailed, vm.LibraryMessage);
        Assert.Empty(vm.Results);
        Assert.Null(vm.LoadingText);
        Assert.False(vm.CanContinue);
    }

    [Fact]
    public async Task An_unexpected_failure_loading_the_library_says_what_to_do()
    {
        _backend.LibraryError = new InvalidOperationException("detalhe técnico");
        var vm = await AtLibrary();

        Assert.Equal(Strings.Client_LibraryFailed, vm.LibraryMessage);
        Assert.Null(vm.LoadingText);
    }

    [Fact]
    public async Task Reading_the_library_shows_progress_and_then_clears_it()
    {
        _backend.LibraryGate = new TaskCompletionSource();
        _backend.LibraryProgress = (3, 10);
        _backend.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]);
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = [GodHand];
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        var going = vm.NextCommand.ExecuteAsync(null);   // read -> choose: the library is read now

        Assert.Equal("Lendo o acervo… 3 de 10", vm.LoadingText);
        _backend.LibraryGate.SetResult();
        await going;

        Assert.Null(vm.LoadingText);
        Assert.Single(vm.Results);
    }

    [Fact]
    public async Task Search_finds_by_word_ignoring_accents_and_case()
    {
        var vm = await AtLibrary();
        Assert.Equal(4, vm.Results.Count);

        vm.Query = "GOD war";

        Assert.Equal(["God of War (BR)", "God of War II (USA)"], vm.Results.Select(r => r.Name).ToArray());
    }

    [Fact]
    public async Task Marks_survive_changing_the_search()
    {
        var vm = await AtLibrary();
        vm.Query = "god";
        var row = Row(vm, "God Hand (USA)");
        row.IsChosen = true;

        vm.Query = "final";
        Assert.DoesNotContain(vm.Results, r => r.Name == "God Hand (USA)");
        Assert.Equal(["God Hand (USA)"], vm.Chosen.Select(r => r.Name).ToArray());

        vm.Query = "god";
        Assert.True(Row(vm, "God Hand (USA)").IsChosen);
        Assert.Same(row, Row(vm, "God Hand (USA)"));
        Assert.Equal([GodHand], vm.BuildChoices().NewGames.ToArray());
    }

    [Fact]
    public async Task Unmarking_in_chosen_unmarks_in_results()
    {
        var vm = await AtLibrary();
        Row(vm, "God Hand (USA)").IsChosen = true;
        Row(vm, "Final Fantasy X (USA)").IsChosen = true;
        Assert.Equal(2, vm.Chosen.Count);

        vm.Chosen.Single(r => r.Name == "God Hand (USA)").IsChosen = false;

        Assert.False(Row(vm, "God Hand (USA)").IsChosen);
        Assert.Equal(["Final Fantasy X (USA)"], vm.Chosen.Select(r => r.Name).ToArray());
        Assert.Equal([Final], vm.BuildChoices().NewGames.ToArray());
    }

    [Fact]
    public async Task Totals_and_remaining_in_add_only()
    {
        var vm = await AtLibrary();
        Row(vm, "God Hand (USA)").IsChosen = true;
        Row(vm, "God of War II (USA)").IsChosen = true;

        var free = vm.Reading!.Stick.FreeBytes;
        var remaining = free - 7 * Gib - 2 * ClientPlanner.NewGameArtEstimateBytes - CopyPlanner.SpareBytes;
        Assert.Equal($"Pendrive: PS2, livres {Format.Size(free)}", vm.HeaderText);
        Assert.Equal("Marcados: 2 jogos · 7,0 GB", vm.ChosenText);
        Assert.Equal($"Sobram: {Format.Size(remaining)}", vm.RemainingText);
        Assert.True(vm.CanContinue);

        Row(vm, "God of War II (USA)").IsChosen = false;
        Assert.StartsWith("Marcados: 1 jogo · ", vm.ChosenText);
    }

    [Fact]
    public async Task Totals_and_remaining_in_keep_some()
    {
        var vm = await AtLibrary();
        vm.BackCommand.Execute(null);
        vm.Mode = ClientMode.KeepSome;
        Assert.Equal(ClientMode.KeepSome, vm.Mode);
        vm.Keep.Single(k => k.Key.Contains("SCUS_973.99")).Checked = false;
        vm.Keep.Single(k => k.Key.Contains("SLES_500.00")).Checked = false;   // only Final Fantasy X (1 GiB) stays
        await vm.NextCommand.ExecuteAsync(null);
        Row(vm, "God Hand (USA)").IsChosen = true;

        var space = ClientPlanner.Space(vm.BuildChoices());
        Assert.True(space.StayingBytes > 0);
        Assert.Equal($"Sobram: {Format.Size(space.RemainingBytes)}", vm.RemainingText);
        Assert.Equal($"Pendrive: PS2, livres {Format.Size(space.CapacityBytes - space.StayingBytes)}", vm.HeaderText);
        Assert.NotEqual(vm.Reading!.Stick.FreeBytes, space.CapacityBytes);   // the formatted stick, not the free space of now
    }

    [Fact]
    public async Task Not_fitting_disables_continue_and_says_how_much()
    {
        var vm = await AtLibrary(Lib("Jogo Enorme", "SLUS_900.01", 40 * Gib), GodHand);
        Row(vm, "God Hand (USA)").IsChosen = true;
        Assert.True(vm.CanContinue);
        Assert.True(vm.NextCommand.CanExecute(null));

        Row(vm, "Jogo Enorme").IsChosen = true;

        var over = -ClientPlanner.Space(vm.BuildChoices()).RemainingBytes;
        Assert.False(vm.CanContinue);
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.Equal($"Passa {Format.Size(over)} do espaço. Desmarque jogos.", vm.RemainingText);

        Row(vm, "Jogo Enorme").IsChosen = false;
        Assert.True(vm.CanContinue);
        Assert.StartsWith("Sobram: ", vm.RemainingText);
    }

    [Fact]
    public async Task AlreadyOnStick_CannotBeChosen()
    {
        var vm = await AtLibrary();

        Assert.True(Row(vm, "God of War (BR)").AlreadyOnStick);
        Assert.False(Row(vm, "God of War (BR)").CanChoose);
        Assert.True(Row(vm, "God Hand (USA)").CanChoose);
        Row(vm, "God of War (BR)").IsChosen = true;

        Assert.False(Row(vm, "God of War (BR)").IsChosen);
        Assert.Empty(vm.Chosen);
        Assert.False(vm.CanContinue);
        Assert.Empty(vm.BuildChoices().NewGames);
    }

    private async Task<ClientViewModel> AtKeepSomeWithTwoOnStick()
    {
        var onStick1 = Lib("Jogo Um (USA)", "SLUS_209.99");
        var onStick2 = Lib("Jogo Dois (USA)", "SLUS_209.98");
        _backend.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X"), Iso("SLUS_209.99", "Jogo Um"), Iso("SLUS_209.98", "Jogo Dois")]);
        _backend.Disk = new StickDisk(new DiskChoice(FakeFormat.Disk(4, volumes: FakeFormat.Volume(Root)), _ => DriveType.Removable), null);
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = [onStick1, onStick2, GodHand];
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);   // read -> choose
        vm.Mode = ClientMode.KeepSome;
        vm.Keep.Single(k => k.Key.Contains("SLUS_209.99")).Checked = false;
        vm.Keep.Single(k => k.Key.Contains("SLUS_209.98")).Checked = false;
        Assert.Equal(ClientStep.Choose, vm.Step);
        return vm;
    }

    [Fact]
    public async Task KeepSome_UnkeepFrees_LibraryRow()
    {
        var vm = await AtKeepSomeWithTwoOnStick();
        Assert.True(Row(vm, "Jogo Um (USA)").CanChoose);

        vm.Keep.Single(k => k.Key.Contains("SLUS_209.99")).Checked = true;
        Assert.False(Row(vm, "Jogo Um (USA)").CanChoose);
        vm.Keep.Single(k => k.Key.Contains("SLUS_209.99")).Checked = false;
        Assert.True(Row(vm, "Jogo Um (USA)").CanChoose);
    }

    [Fact]
    public async Task SwitchToAddOnly_UnmarksChosenOnStick()
    {
        var vm = await AtKeepSomeWithTwoOnStick();
        Row(vm, "Jogo Um (USA)").IsChosen = true;
        Row(vm, "God Hand (USA)").IsChosen = true;
        Assert.Equal(2, vm.Chosen.Count);

        vm.Mode = ClientMode.AddOnly;

        Assert.False(Row(vm, "Jogo Um (USA)").IsChosen);
        Assert.True(Row(vm, "God Hand (USA)").IsChosen);
        Assert.Equal("1 jogo desmarcado porque já está no pendrive.", vm.ModeNotice);

        vm.Mode = ClientMode.KeepSome;
        Assert.False(Row(vm, "Jogo Um (USA)").IsChosen);
        Assert.Null(vm.ModeNotice);
    }

    [Fact]
    public async Task SwitchToAddOnly_UnmarksSeveral()
    {
        var vm = await AtKeepSomeWithTwoOnStick();
        Row(vm, "Jogo Um (USA)").IsChosen = true;
        Row(vm, "Jogo Dois (USA)").IsChosen = true;

        vm.Mode = ClientMode.AddOnly;

        Assert.Empty(vm.Chosen);
        Assert.Equal("2 jogos desmarcados porque já estão no pendrive.", vm.ModeNotice);
    }

    [Fact]
    public async Task NewJob_ClearsEverything()
    {
        var ffx = Iso("SLUS_203.12", "Final Fantasy X");
        _backend.Reading = Reading([ffx, Iso("SCUS_973.99", "God of War")], Exam(names: [Fix(ffx, "Final Fantasy X")]));
        _backend.Disk = new StickDisk(new DiskChoice(FakeFormat.Disk(4, volumes: FakeFormat.Volume(Root)), _ => DriveType.Removable), null);
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = [GodHand, GodOfWar2, Final];
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        vm.NameFixes[0].Accept = true;
        vm.SetManualArt("manual-" + "SLUS_212.60", new ArtSelection(new Dictionary<Core.Art.ArtType, Core.Art.ArtOption>(), new Dictionary<Core.Art.ArtType, string>()));
        await vm.NextCommand.ExecuteAsync(null);   // fix
        await vm.NextCommand.ExecuteAsync(null);   // choose
        vm.Mode = ClientMode.AddOnly;
        vm.Query = "god";
        Row(vm, "God Hand (USA)").IsChosen = true;
        Row(vm, "God of War II (USA)").IsChosen = true;
        Assert.Equal(2, vm.Chosen.Count);
        await vm.NextCommand.ExecuteAsync(null);   // review
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Result, vm.Step);

        await vm.NewJobCommand.ExecuteAsync(null);

        Assert.Empty(vm.Chosen);
        Assert.DoesNotContain(vm.Results, r => r.IsChosen);
        Assert.Equal("", vm.Query);
        Assert.Null(vm.Mode);
        Assert.Null(vm.ModeNotice);
        var choices = vm.BuildChoices();
        Assert.Empty(choices.NewGames);
        Assert.Empty(choices.ManualArt);
        Assert.Empty(choices.AcceptedRenames);
        Assert.Equal(ProfileId.Ps2ExFat, vm.SelectedProfile);
    }

    [Fact]
    public async Task BuildChoices_AcceptedRenames()
    {
        var a = Iso("SLUS_203.12", "Final Fantasy X");
        var b = Iso("SCUS_973.99", "God of War");
        _backend.Reading = Reading([a, b], Exam(names: [Fix(a, "Final Fantasy X"), Fix(b, "God of War")]));
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        vm.NameFixes[0].Accept = true;
        vm.NameFixes[1].Accept = false;

        var choices = vm.BuildChoices();

        Assert.Equal([vm.NameFixes[0].Fix.Key], choices.AcceptedRenames.ToArray());
    }

    [Fact]
    public async Task Titles_load_with_the_reading_and_a_failure_is_silent()
    {
        _backend.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]);
        _backend.TitlesError = new IOException("sem rede");
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());

        Assert.NotNull(vm.Reading);
        Assert.Null(vm.ReadError);
        Assert.Null(vm.BuildChoices().TitleDb);

        _backend.TitlesError = null;
        await vm.SetDriveAsync(Target());
        Assert.NotNull(vm.BuildChoices().TitleDb);
    }

    [Fact]
    public async Task Next_on_the_choose_step_needs_a_choice_that_fits_and_goes_to_review()
    {
        var vm = await AtLibrary();
        Assert.False(vm.CanContinue);
        Assert.False(vm.NextCommand.CanExecute(null));

        Row(vm, "God Hand (USA)").IsChosen = true;
        Assert.True(vm.NextCommand.CanExecute(null));
        await vm.NextCommand.ExecuteAsync(null);

        Assert.Equal(ClientStep.Review, vm.Step);
    }

    [Fact]
    public async Task Library_loads_once_and_again_when_the_folder_changes()
    {
        var vm = await AtLibrary();
        Row(vm, "God Hand (USA)").IsChosen = true;
        Assert.Equal([LibraryFolder], _backend.LibraryLoads);

        vm.BackCommand.Execute(null);
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal([LibraryFolder], _backend.LibraryLoads);          // same folder: not read again
        Assert.True(Row(vm, "God Hand (USA)").IsChosen);               // and the marks are still there

        vm.BackCommand.Execute(null);
        _backend.Settings = new AppSettings(@"C:\outro-acervo");
        _backend.Library = [Lib("Outro Jogo", "SLUS_777.01")];
        await vm.NextCommand.ExecuteAsync(null);

        Assert.Equal([LibraryFolder, @"C:\outro-acervo"], _backend.LibraryLoads);
        Assert.Equal(["Outro Jogo"], vm.Results.Select(r => r.Name).ToArray());
        Assert.Empty(vm.Chosen);
    }

    // ---- PS1 games ----

    private const string Ps1Folder = @"C:\acervo-ps1-de-teste";
    private const long Mib = 1024L * 1024;

    private static Ps1Game Ps1(string name, int discs = 1, long discBytes = 300 * Mib, string? problem = null, string? code = "SLUS_009.02")
    {
        var list = Enumerable.Range(1, discs).Select(n => new Ps1Disc(n, Ps1SourceKind.Cue,
            Path.Combine(Ps1Folder, discs == 1 ? name + ".cue" : $"{name} (Disc {n}).cue"), discBytes, DateTime.UtcNow)).ToList();
        return new Ps1Game(list[0].Path, name, Ps1Names.OplTitle(name), list, code is null ? null : new GameCode(code), problem);
    }

    [Fact]
    public void Library_row_shows_the_cue_note()
    {
        var corrected = Ps1("Crash Bandicoot (USA)") with { Note = CueFiles.NoteFor(["Crash.bin"]) };
        Assert.Equal(CueFiles.NoteFor(["Crash.bin"]), new LibraryRow(corrected).Note);

        var noCode = Ps1("Crash Bandicoot (USA)", code: null) with { Note = CueFiles.NoteFor(["Crash.bin"]) };
        Assert.Equal(CueFiles.NoteFor(["Crash.bin"]) + "\n" + Strings.Client_Ps1NoCode, new LibraryRow(noCode).Note);

        Assert.Equal(Strings.Client_Ps1NoCode, new LibraryRow(Ps1("Crash Bandicoot (USA)", code: null)).Note);
        Assert.Null(new LibraryRow(Ps1("Crash Bandicoot (USA)")).Note);
    }

    private static readonly Ps1Game Crash = Ps1("Crash Bandicoot (USA)");
    private static readonly Ps1Game Ff7 = Ps1("Final Fantasy VII (USA)", discs: 3);

    private async Task<ClientViewModel> AtLibraryWithPs1(StickReading? reading = null, params Ps1Game[] ps1)
    {
        _backend.Reading = reading ?? Reading([Iso("SLUS_203.12", "Final Fantasy X"), Iso("SCUS_973.99", "God of War")]);
        _backend.Disk = new StickDisk(new DiskChoice(FakeFormat.Disk(4, volumes: FakeFormat.Volume(Root)), _ => DriveType.Removable), null);
        _backend.Settings = new AppSettings(LibraryFolder, Ps1Folder);
        _backend.Library = [GodHand, Final];
        _backend.Ps1Library = ps1.Length > 0 ? ps1 : [Crash, Ff7];
        var vm = new ClientViewModel(_backend, _art, _dialogs);
        await vm.SetDriveAsync(Target());
        await vm.NextCommand.ExecuteAsync(null);   // read -> choose
        vm.Mode = ClientMode.AddOnly;
        Assert.Equal(ClientStep.Choose, vm.Step);
        return vm;
    }

    [Fact]
    public async Task Ps1RowsAppearWithTag()
    {
        var vm = await AtLibraryWithPs1();

        Assert.Equal([Ps1Folder], _backend.Ps1Loads);
        Assert.True(vm.ShowFilter);
        Assert.Equal(["Crash Bandicoot (USA)", "Final Fantasy VII (USA)", "Final Fantasy X (USA)", "God Hand (USA)"],
            vm.Results.Select(r => r.Name).ToArray());
        var crash = Row(vm, "Crash Bandicoot (USA)");
        Assert.True(crash.IsPs1);
        Assert.Same(Crash, crash.Ps1);
        Assert.Null(crash.Game);
        Assert.Equal("PS1", crash.PlatformText);
        Assert.Equal("1 disco", crash.DiscsText);
        Assert.Equal(Crash.SizeBytes, crash.SizeBytes);
        Assert.Equal("3 discos", Row(vm, "Final Fantasy VII (USA)").DiscsText);
        var hand = Row(vm, "God Hand (USA)");
        Assert.False(hand.IsPs1);
        Assert.Equal("PS2", hand.PlatformText);
        Assert.Equal("", hand.DiscsText);
        Assert.NotEqual(crash.Key, hand.Key);

        vm.Query = "final";
        Assert.Equal(["Final Fantasy VII (USA)", "Final Fantasy X (USA)"], vm.Results.Select(r => r.Name).ToArray());
    }

    [Fact]
    public async Task MissingPs1FolderShowsItsOwnMessage()
    {
        _backend.Ps1LibraryError = new DirectoryNotFoundException("A pasta dos jogos de PS1 não foi encontrada. Escolha outra nas Configurações.");

        var vm = await AtLibraryWithPs1();

        Assert.Equal(Strings.Client_Ps1LibraryFailed, vm.LibraryMessage);
        Assert.Null(vm.LoadingText);
    }

    [Fact]
    public async Task Ps1FolderReadErrorSaysWhatToDo()
    {
        _backend.Ps1LibraryError = new IOException("O nome de rede especificado não está mais disponível.");

        var vm = await AtLibraryWithPs1();

        Assert.Equal(Strings.Client_Ps1LibraryFailed, vm.LibraryMessage);
        Assert.Null(vm.LoadingText);
        Assert.Contains("God Hand (USA)", vm.Results.Select(r => r.Name));   // the PS2 games still show
    }

    [Fact]
    public async Task FilterPs1ShowsOnlyPs1()
    {
        var vm = await AtLibraryWithPs1();
        Assert.Equal(LibraryFilter.All, vm.Filter);

        vm.Filter = LibraryFilter.Ps1;
        Assert.Equal(["Crash Bandicoot (USA)", "Final Fantasy VII (USA)"], vm.Results.Select(r => r.Name).ToArray());
        Assert.True(vm.IsFilterPs1);

        vm.Query = "final";
        Assert.Equal(["Final Fantasy VII (USA)"], vm.Results.Select(r => r.Name).ToArray());

        vm.IsFilterPs2 = true;
        Assert.Equal(LibraryFilter.Ps2, vm.Filter);
        Assert.Equal(["Final Fantasy X (USA)"], vm.Results.Select(r => r.Name).ToArray());

        vm.IsFilterAll = true;
        Assert.Equal(2, vm.Results.Count);
    }

    [Fact]
    public async Task NoPs1FolderNoFilterNoChange()
    {
        _backend.Ps1Library = [Crash];   // not read: no PS1 folder in the settings
        var vm = await AtLibrary();

        Assert.False(vm.ShowFilter);
        Assert.Empty(_backend.Ps1Loads);
        Assert.Null(vm.LibraryMessage);
        Assert.All(vm.Results, r => Assert.False(r.IsPs1));
        Assert.Equal(4, vm.Results.Count);
        Row(vm, "God Hand (USA)").IsChosen = true;
        Assert.Empty(vm.BuildChoices().NewPs1Games);
        Assert.Equal([GodHand], vm.BuildChoices().NewGames.ToArray());
    }

    [Fact]
    public async Task ChoosingPs1CountsSpace()
    {
        var vm = await AtLibraryWithPs1();
        Assert.False(vm.CanContinue);

        Row(vm, "Final Fantasy VII (USA)").IsChosen = true;

        var choices = vm.BuildChoices();
        Assert.Equal([Ff7], choices.NewPs1Games.ToArray());
        Assert.Empty(choices.NewGames);
        Assert.Equal(["Final Fantasy VII (USA)"], vm.Chosen.Select(r => r.Name).ToArray());
        Assert.Equal($"Marcados: 1 jogo · {Format.Size(Ff7.SizeBytes)}", vm.ChosenText);
        var space = ClientPlanner.Space(choices);
        Assert.Equal($"Sobram: {Format.Size(space.RemainingBytes)}", vm.RemainingText);
        Assert.True(vm.Reading!.Stick.FreeBytes - space.RemainingBytes > Ff7.SizeBytes + ClientPlanner.Ps1FixedBytes);
        Assert.True(vm.CanContinue);
        Assert.StartsWith("Entra 1 jogo", vm.ChooseSummaryText);
    }

    [Fact]
    public async Task Ps1ProblemRowCannotBeChosen()
    {
        var broken = new Ps1Game(Path.Combine(Ps1Folder, "Tekken 3 (USA).7z"), "Tekken 3 (USA)", "Tekken 3", [], null,
            "Este formato ainda não é aceito. Extraia o arquivo e deixe o .cue e os .bin na pasta.");
        var vm = await AtLibraryWithPs1(null, Crash, broken);
        var row = Row(vm, "Tekken 3 (USA)");

        Assert.Equal(broken.Problem, row.Problem);
        Assert.False(row.CanChoose);
        Assert.Equal("", row.DiscsText);
        row.IsChosen = true;

        Assert.False(row.IsChosen);
        Assert.Empty(vm.Chosen);
        Assert.Empty(vm.BuildChoices().NewPs1Games);
        Assert.Null(Row(vm, "Crash Bandicoot (USA)").Problem);
        Assert.True(Row(vm, "Crash Bandicoot (USA)").CanChoose);
    }

    [Fact]
    public async Task Ps1AlreadyOnStickRow()
    {
        var reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]) with { Ps1Vcds = [Ps1Names.VcdFileName(Crash, 1)] };
        var vm = await AtLibraryWithPs1(reading);
        var crash = Row(vm, "Crash Bandicoot (USA)");

        Assert.True(crash.AlreadyOnStick);
        Assert.False(crash.CanChoose);
        Assert.False(Row(vm, "Final Fantasy VII (USA)").AlreadyOnStick);
        crash.IsChosen = true;
        Assert.False(crash.IsChosen);
        Assert.Empty(vm.BuildChoices().NewPs1Games);
    }

    [Fact]
    public async Task Ps1FolderChangeReloadsOnlyThePs1List()
    {
        var vm = await AtLibraryWithPs1();
        Row(vm, "God Hand (USA)").IsChosen = true;
        Row(vm, "Crash Bandicoot (USA)").IsChosen = true;

        _backend.Settings = new AppSettings(LibraryFolder, @"C:\outra-pasta-ps1");
        _backend.Ps1Library = [Ps1("Spyro the Dragon (USA)")];
        await vm.LibraryChangedAsync();

        Assert.Equal([LibraryFolder], _backend.LibraryLoads);
        Assert.Equal([Ps1Folder, @"C:\outra-pasta-ps1"], _backend.Ps1Loads);
        Assert.Equal(["Final Fantasy X (USA)", "God Hand (USA)", "Spyro the Dragon (USA)"], vm.Results.Select(r => r.Name).ToArray());
        Assert.Equal(["God Hand (USA)"], vm.Chosen.Select(r => r.Name).ToArray());   // the PS2 mark stays

        _backend.Settings = new AppSettings(LibraryFolder);
        await vm.LibraryChangedAsync();
        Assert.False(vm.ShowFilter);
        Assert.Equal(["Final Fantasy X (USA)", "God Hand (USA)"], vm.Results.Select(r => r.Name).ToArray());
    }

    [Fact]
    public async Task ReviewListsTheChosenPs1Games()
    {
        var vm = await AtLibraryWithPs1();
        Row(vm, "Crash Bandicoot (USA)").IsChosen = true;
        Row(vm, "God Hand (USA)").IsChosen = true;

        await vm.NextCommand.ExecuteAsync(null);

        Assert.Equal(ClientStep.Review, vm.Step);
        Assert.Equal([Crash], vm.Plan!.EnteringPs1.ToArray());
        var entering = vm.ReviewBlocks.Single(b => b.Title == "ENTRA");
        Assert.StartsWith("2 jogos", entering.Summary);
        var line = entering.Lines.Single(l => l.Text == "+ Crash Bandicoot (USA)");
        Assert.Equal("PS1", line.Note);
        Assert.Contains(vm.ReviewBlocks.Single(b => b.Title == "O QUE SERÁ FEITO").Lines, l => l.Text == "Copiar 2 jogos novos");
    }
}
