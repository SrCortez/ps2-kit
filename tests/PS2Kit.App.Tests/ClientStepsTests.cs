using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Settings;
using static PS2Kit.App.Tests.Fakes.ClientSample;

namespace PS2Kit.App.Tests;

/// <summary>Steps 1 to 3 of the "Atualizar pendrive" screen, with fakes only: no disk, no network, no real stick.</summary>
public sealed class ClientStepsTests
{
    private readonly FakeClientBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDialogs _dialogs = new();

    private ClientViewModel Vm() => new(_backend, _art, _dialogs);

    private static StickDisk FormattableDisk(string root = Root) =>
        new(new DiskChoice(FakeFormat.Disk(4, volumes: FakeFormat.Volume(root)), _ => DriveType.Removable), null);

    private async Task<ClientViewModel> Open(StickReading reading, bool formattable = true)
    {
        _backend.Reading = reading;
        _backend.Disk = formattable ? FormattableDisk() : new StickDisk(null, "Não dá para formatar.");
        var vm = Vm();
        await vm.SetDriveAsync(Target());
        return vm;
    }

    private static StickReading ThreeGames(ExamResult? exam = null, TargetFileSystem fs = TargetFileSystem.ExFat, uint? serial = 7,
        IReadOnlyDictionary<string, int>? extents = null) =>
        Reading([Iso("SLUS_203.12", "Final Fantasy X"), Iso("SCUS_973.99", "God of War"), Ul("SLES_500.00", "Gran Turismo")], exam, fs, serial, extents: extents);

    // ---- step 1 ----

    [Fact]
    public async Task Changing_drive_goes_back_to_step_one_and_reads()
    {
        var vm = await Open(ThreeGames());
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, vm.Step);

        _backend.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]);
        await vm.SetDriveAsync(Target(@"F:\"));

        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.Equal([Root, @"F:\"], _backend.Reads);
        Assert.Contains("— 1 jogo,", vm.Summary);
        Assert.Single(vm.Keep);
        Assert.Null(vm.Mode);
    }

    [Fact]
    public async Task An_unexpected_failure_while_reading_also_shows_what_to_do()
    {
        _backend.ReadError = new InvalidOperationException("detalhe técnico que o usuário não entende");
        var vm = Vm();
        await vm.SetDriveAsync(Target());

        Assert.Equal(Strings.Client_ReadFailed, vm.ReadError);
        Assert.Null(vm.Reading);
        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task A_slow_reading_of_the_old_drive_never_overwrites_the_new_one()
    {
        _backend.ReadGate = new TaskCompletionSource();
        _backend.Reading = ThreeGames();
        var vm = Vm();
        var first = vm.SetDriveAsync(Target());
        Assert.True(vm.IsBusy);

        _backend.ReadGate = null;
        _backend.Reading = Reading([Iso("SLUS_203.12", "Final Fantasy X")]);
        await vm.SetDriveAsync(Target(@"F:\"));
        await first;

        Assert.Single(vm.Keep);
        Assert.StartsWith("Pendrive (F:)", vm.Summary);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Summary_says_games_and_used_space()
    {
        var vm = await Open(ThreeGames());

        Assert.Equal("Pendrive (E:) — 3 jogos, 1,2 GB usados", vm.Summary);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.ReadError);
    }

    [Fact]
    public async Task A_stick_that_cannot_be_read_shows_what_to_do_and_blocks_next()
    {
        _backend.ReadError = new IOException("A unidade não está pronta. Confira se o pendrive está conectado e tente de novo.");
        var vm = Vm();
        await vm.SetDriveAsync(Target());

        Assert.Equal(Strings.Client_ReadFailed, vm.ReadError);
        Assert.Null(vm.Reading);
        Assert.Null(vm.Summary);
        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Without_anything_to_fix_next_goes_straight_to_choose()
    {
        var vm = await Open(ThreeGames());

        Assert.Equal(0, vm.FixCount);
        await vm.NextCommand.ExecuteAsync(null);

        Assert.Equal(ClientStep.Choose, vm.Step);
    }

    // ---- step 2 ----

    [Fact]
    public async Task Fix_all_accepts_names_and_art()
    {
        var ff = Iso("SLUS_203.12", "FFX", file: "ffx.iso");
        var gow = Iso("SCUS_973.99", "GOW", file: "gow.iso");
        var vm = await Open(Reading([ff, gow], Exam(names: [Fix(ff, "Final Fantasy X"), Fix(gow, "God of War")], art: [Gap(ff)])));
        Assert.Equal(2, vm.FixCount); // names + art are two lines of the list
        Assert.All(vm.NameFixes, f => Assert.False(f.Accept));

        vm.FixAllCommand.Execute(null);

        var choices = vm.BuildChoices();
        Assert.Equal(vm.NameFixes.Count, choices.Titles.Count);
        Assert.Equal("Final Fantasy X", choices.Titles[StickExam.KeyOf(ff)]);
        Assert.Equal("God of War", choices.Titles[StickExam.KeyOf(gow)]);
        Assert.True(choices.FillArt);
        Assert.All(vm.NameFixes, f => Assert.True(f.Accept));
    }

    [Fact]
    public async Task Skip_fix_keeps_everything_as_is()
    {
        var ff = Iso("SLUS_203.12", "FFX", file: "ffx.iso");
        var vm = await Open(Reading([ff], Exam(names: [Fix(ff, "Final Fantasy X")], art: [Gap(ff)])));
        vm.FixAllCommand.Execute(null);

        await vm.SkipFixCommand.ExecuteAsync(null);

        var choices = vm.BuildChoices();
        Assert.Empty(choices.Titles);
        Assert.False(choices.FillArt);
        Assert.Empty(choices.DeletedStrays);
        Assert.Empty(choices.DuplicateKeep);
        Assert.All(vm.NameFixes, f => Assert.False(f.Accept));
    }

    [Fact]
    public async Task Skip_fix_undoes_every_choice_of_step_two_and_goes_to_step_three()
    {
        var a = Iso("SLUS_203.12", "FFX", file: "SLUS_203.12.FFX.iso");
        var b = Iso("SLUS_203.12", "FFX", file: "SLUS_203.12.FFX (2).iso");
        var group = new DuplicateGroup(new GameCode("SLUS_203.12"), [a, b], true);
        var strays = new[] { new StrayEntry("lixo.txt", 10, false, "Arquivo que não é de jogo nem do OPL.") };
        _art.WithSingle(ArtType.COV);
        var vm = await Open(Reading([a, b], Exam(names: [Fix(a, "Final Fantasy X")], art: [Gap(a)], duplicates: [group], strays: strays)));
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Fix, vm.Step);
        vm.FixAllCommand.Execute(null);
        vm.DuplicateRows[0].ChosenKey = StickExam.KeyOf(b);
        vm.StrayRows[0].Delete = true;
        vm.OpenArtCommand.Execute(vm.ArtRows[0]);
        var picker = Assert.Single(_dialogs.OpenedPickers);
        await picker.LoadAsync();
        await picker.SaveCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.BuildChoices().ManualArt);

        await vm.SkipFixCommand.ExecuteAsync(null);

        Assert.Equal(ClientStep.Choose, vm.Step);
        var choices = vm.BuildChoices();
        Assert.Empty(choices.Titles);
        Assert.False(choices.FillArt);
        Assert.Empty(choices.ManualArt);
        Assert.Empty(choices.DuplicateKeep);
        Assert.Empty(choices.DeletedStrays);
        Assert.False(vm.StrayRows[0].Delete);
        Assert.False(vm.ArtRows[0].HasSelection);
        Assert.Empty(ClientPlanner.Build(choices).DeletedStrays);   // no stray is deleted by the job
    }

    [Fact]
    public async Task Edited_title_shows_the_final_name()
    {
        var gow = Iso("SCUS_973.99", "gow", file: "gow.iso");
        var vm = await Open(Reading([gow], Exam(names: [Fix(gow, "God Of War")]), fs: TargetFileSystem.Fat32));
        var row = Assert.Single(vm.NameFixes);

        row.EditableTitle = "God of War";

        Assert.Equal("SCUS_973.99.God of War.iso", row.FinalName);
        row.Accept = true;
        Assert.Equal("God of War", vm.BuildChoices().Titles[row.Key]);

        row.EditableTitle = "  ";   // emptied: the proposed title comes back instead of a nameless game
        Assert.Equal("SCUS_973.99.God Of War.iso", row.FinalName);
    }

    [Fact]
    public async Task Edited_title_on_exfat_shows_the_name_with_the_code()
    {
        var gow = Iso("SCUS_973.99", "gow", file: "gow.iso");
        var vm = await Open(Reading([gow], Exam(names: [Fix(gow, "God Of War")]), fs: TargetFileSystem.ExFat));
        var row = Assert.Single(vm.NameFixes);

        row.EditableTitle = "God of War";

        Assert.Equal("SCUS_973.99.God of War.iso", row.FinalName);
    }

    [Fact]
    public async Task A_ul_game_final_name_uses_the_ul_cfg_rule()
    {
        var gt = Ul("SLES_500.00", "Gran Turismo");
        var vm = await Open(Reading([gt], Exam(names: [Fix(gt, "Gran Turismo 4")])));

        var row = Assert.Single(vm.NameFixes);

        Assert.Equal(StickExam.FinalName(gt, "Gran Turismo 4", IsoNaming.Old), row.FinalName);
        Assert.Equal("Gran Turismo 4", row.FinalName); // ul.cfg holds the name without code nor extension
    }

    [Fact]
    public async Task Duplicates_keep_both_until_a_choice()
    {
        var a = Iso("SLUS_203.12", "FFX", file: "SLUS_203.12.FFX.iso");
        var b = Iso("SLUS_203.12", "FFX", file: "SLUS_203.12.FFX (2).iso");
        var group = new DuplicateGroup(new GameCode("SLUS_203.12"), [a, b], true);
        var vm = await Open(Reading([a, b], Exam(duplicates: [group])));
        var row = Assert.Single(vm.DuplicateRows);
        Assert.Null(row.ChosenKey);
        Assert.Empty(vm.BuildChoices().DuplicateKeep);

        row.ChosenKey = StickExam.KeyOf(b);
        Assert.Equal(StickExam.KeyOf(b), vm.BuildChoices().DuplicateKeep["SLUS_203.12"]);

        row.ChosenKey = @"E:\DVD\outro.iso";   // not one of the copies: ignored
        Assert.Equal(StickExam.KeyOf(b), row.ChosenKey);

        row.ChosenKey = null;                   // back to "os dois"
        Assert.Empty(vm.BuildChoices().DuplicateKeep);
    }

    [Fact]
    public async Task Two_ul_copies_cannot_be_chosen_between()
    {
        var a = Ul("SLES_500.00", "Gran Turismo");
        var b = Ul("SLES_500.00", "Gran Turismo");
        var group = new DuplicateGroup(new GameCode("SLES_500.00"), [a, b], false);
        var vm = await Open(Reading([a, b], Exam(duplicates: [group])));
        var row = Assert.Single(vm.DuplicateRows);

        row.ChosenKey = StickExam.KeyOf(a);

        Assert.Null(row.ChosenKey);
        Assert.Empty(vm.BuildChoices().DuplicateKeep);
        Assert.False(string.IsNullOrWhiteSpace(row.Note));
    }

    [Fact]
    public async Task Strays_are_deleted_only_when_marked()
    {
        var strays = new[]
        {
            new StrayEntry("Fotos", 5 * Gib, true, "Pasta que não é do OPL nem de jogo.", 20),
            new StrayEntry("lixo.txt", 10, false, "Arquivo que não é de jogo nem do OPL."),
        };
        var vm = await Open(ThreeGames(Exam(strays: strays)));
        Assert.Equal(2, vm.StrayRows.Count);
        Assert.Empty(vm.BuildChoices().DeletedStrays);

        vm.StrayRows.Single(s => s.RelativePath == "lixo.txt").Delete = true;

        Assert.Equal(["lixo.txt"], vm.BuildChoices().DeletedStrays);
    }

    [Fact]
    public async Task Art_picker_in_step_two_writes_nothing()
    {
        var ff = Iso("SLUS_203.12", "Final Fantasy X");
        _art.WithSingle(ArtType.COV);
        var vm = await Open(Reading([ff], Exam(art: [Gap(ff)])));
        var row = Assert.Single(vm.ArtRows);
        Assert.False(row.HasSelection);

        vm.OpenArtCommand.Execute(row);
        var picker = Assert.Single(_dialogs.OpenedPickers);
        Assert.True(picker.IsPendingGame);
        await picker.LoadAsync();
        await picker.SaveCommand.ExecuteAsync(null);

        Assert.Empty(_art.Installs);
        Assert.Empty(_art.LocalInstalls);
        Assert.True(row.HasSelection);
        var manual = vm.BuildChoices().ManualArt[StickExam.KeyOf(ff)];
        Assert.Equal(FakeArtService.Option(ArtType.COV, "COV").Source, manual.Chosen[ArtType.COV].Source);
        Assert.Empty(manual.LocalImages);
    }

    [Fact]
    public async Task Reopening_the_art_picker_starts_from_what_was_saved()
    {
        var ff = Iso("SLUS_203.12", "Final Fantasy X");
        _art.WithVariations(ArtType.COV, "C", 3);
        var vm = await Open(Reading([ff], Exam(art: [Gap(ff)])));
        var row = vm.ArtRows[0];
        vm.OpenArtCommand.Execute(row);
        var first = _dialogs.OpenedPickers[0];
        await first.LoadAsync();
        first.Slot(ArtType.COV).Next.Execute(null);
        await first.SaveCommand.ExecuteAsync(null);
        var saved = row.Selection!.Chosen[ArtType.COV].Source;

        vm.OpenArtCommand.Execute(row);
        var second = _dialogs.OpenedPickers[1];
        await second.LoadAsync();

        Assert.Equal(saved, second.CurrentSelection().Chosen[ArtType.COV].Source);
        Assert.Empty(_art.Installs);
    }

    // ---- step 3 ----

    [Fact]
    public async Task Keep_some_starts_a_game_without_code_unmarked()
    {
        var noCode = Iso("SLUS_203.12", "Sem codigo", file: "sem.iso") with { Code = null };
        var vm = await Open(Reading([Iso("SCUS_973.99", "God of War"), noCode]));
        vm.Mode = ClientMode.KeepSome;

        Assert.Equal(2, vm.Keep.Count);
        Assert.True(Assert.Single(vm.Keep, k => k.Key != StickExam.KeyOf(noCode)).Checked);
        Assert.False(Assert.Single(vm.Keep, k => k.Key == StickExam.KeyOf(noCode)).Checked);
        Assert.DoesNotContain(StickExam.KeyOf(noCode), vm.BuildChoices().Kept);
        Assert.DoesNotContain(ClientPlanner.Build(vm.BuildChoices()).Problems, p => p.Contains("não tem código"));
    }

    [Fact]
    public async Task Keep_some_starts_all_marked_with_total()
    {
        var vm = await Open(ThreeGames(Exam(folders: [new OplFolder("VMC", 2 * Gib, 3)],
            strays: [new StrayEntry("lixo.txt", 10, false, "Arquivo que não é de jogo nem do OPL.")])));
        vm.Mode = ClientMode.KeepSome;

        Assert.Equal(ClientMode.KeepSome, vm.Mode);
        Assert.Equal(3, vm.Keep.Count);
        Assert.All(vm.Keep, k => Assert.True(k.Checked));
        Assert.Equal("3 jogos (3,0 GB)", vm.KeptTotalText);

        vm.UnmarkAllCommand.Execute(null);
        Assert.Equal("0 jogos", vm.KeptTotalText);
        Assert.Empty(vm.BuildChoices().Kept);

        vm.Keep[1].Checked = true;
        Assert.Equal("1 jogo (1,0 GB)", vm.KeptTotalText);

        vm.MarkAllCommand.Execute(null);
        var choices = vm.BuildChoices();
        Assert.Equal(3, choices.Kept.Count);
        Assert.All(vm.Keep, k => Assert.Contains(k.Key, choices.Kept));
        Assert.Equal(["VMC"], choices.KeptFolders);      // OPL folders start marked
        Assert.Empty(choices.KeptStrays);                // strays start unmarked
        Assert.Empty(choices.DeletedStrays);
    }

    [Fact]
    public async Task Keep_some_starts_with_the_parts_out_of_ul_cfg_marked_because_they_may_be_a_whole_game()
    {
        var part = new StrayEntry("ul.0000ABCD.SLUS_200.00.00", Gib, false, "x") { MaybeGame = true };
        var vm = await Open(ThreeGames(Exam(strays: [part, new StrayEntry("lixo.txt", 10, false, "x")])));
        Assert.True(vm.StrayRows[0].Keep);
        Assert.False(vm.StrayRows[0].Delete);
        Assert.False(vm.StrayRows[1].Keep);
    }

    [Fact]
    public async Task Keep_some_starts_with_the_kit_folder_marked()
    {
        var kit = new StrayEntry("PS2KIT", 100, true, "Cópias de segurança feitas pelo PS2 Kit.") { KeepByDefault = true };
        var vm = await Open(ThreeGames(Exam(strays: [kit])));
        vm.Mode = ClientMode.KeepSome;

        Assert.True(vm.StrayRows[0].Keep);
        Assert.Equal(["PS2KIT"], vm.BuildChoices().KeptStrays);
    }

    [Fact]
    public async Task Keep_some_brings_back_the_strays_that_are_marked()
    {
        var vm = await Open(ThreeGames(Exam(strays: [new StrayEntry("lixo.txt", 10, false, "Arquivo que não é de jogo nem do OPL.")])));
        vm.Mode = ClientMode.KeepSome;
        vm.StrayRows[0].Delete = true;   // step 2's mark means nothing once the stick is formatted
        vm.StrayRows[0].Keep = true;

        var choices = vm.BuildChoices();

        Assert.Equal(["lixo.txt"], choices.KeptStrays);
        Assert.Empty(choices.DeletedStrays);
    }

    [Fact]
    public async Task Add_only_sends_no_kept_set_and_no_folder_list()
    {
        var vm = await Open(ThreeGames(Exam(folders: [new OplFolder("VMC", 2 * Gib, 3)])));
        vm.Mode = ClientMode.AddOnly;
        vm.Keep[0].Checked = false;

        var choices = vm.BuildChoices();

        Assert.Equal(ClientMode.AddOnly, choices.Mode);
        Assert.Empty(choices.Kept);
        Assert.Null(choices.KeptFolders);
    }

    [Fact]
    public async Task Fragmented_fat32_in_add_only_suggests_keep_some()
    {
        var games = ThreeGames(fs: TargetFileSystem.Fat32, extents: new Dictionary<string, int> { [StickExam.KeyOf(Iso("SLUS_203.12", "Final Fantasy X"))] = 3 });
        var vm = await Open(games);

        vm.Mode = ClientMode.AddOnly;
        Assert.NotNull(vm.FragmentationWarning);
        Assert.Contains("Final Fantasy X", vm.FragmentationWarning);
        Assert.Contains("Manter alguns", vm.FragmentationWarning);

        vm.Mode = ClientMode.KeepSome;   // formatting solves it: no warning
        Assert.Null(vm.FragmentationWarning);
    }

    [Fact]
    public async Task Whole_files_on_fat32_give_no_warning()
    {
        var vm = await Open(ThreeGames(fs: TargetFileSystem.Fat32, extents: new Dictionary<string, int> { [StickExam.KeyOf(Iso("SLUS_203.12", "Final Fantasy X"))] = 1 }));

        vm.Mode = ClientMode.AddOnly;

        Assert.Null(vm.FragmentationWarning);
    }

    [Fact]
    public async Task A_stick_with_unknown_serial_cannot_use_keep_some()
    {
        var vm = await Open(ThreeGames(serial: null));

        Assert.False(vm.KeepSomeAvailable);
        Assert.Contains("Somente adicionar", vm.KeepSomeUnavailableReason);
        vm.Mode = ClientMode.KeepSome;
        Assert.Null(vm.Mode);
        vm.Mode = ClientMode.AddOnly;
        Assert.Equal(ClientMode.AddOnly, vm.Mode);
    }

    [Fact]
    public async Task A_test_folder_only_offers_add_only()
    {
        _backend.Reading = ThreeGames();
        _backend.Disk = new StickDisk(null, Strings.Client_TestFolderCannotFormat);
        var vm = Vm();
        await vm.SetDriveAsync(Target(Path.Combine(Path.GetTempPath(), "pasta-de-teste")));

        Assert.False(vm.KeepSomeAvailable);
        Assert.Equal(Strings.Client_TestFolderCannotFormat, vm.KeepSomeUnavailableReason);
        Assert.Null(vm.StickDisk);
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, vm.Step);
        vm.Mode = ClientMode.KeepSome;
        Assert.Null(vm.Mode);
        Assert.False(vm.KeepSomeAvailable);
        Assert.False(vm.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_formattable_stick_offers_keep_some_and_exposes_its_disk()
    {
        var vm = await Open(ThreeGames());

        Assert.True(vm.KeepSomeAvailable);
        Assert.Null(vm.KeepSomeUnavailableReason);
        Assert.Equal(4, vm.StickDisk!.Disk.Number);
        Assert.Equal([Root], _backend.DiskRequests);
    }

    [Fact]
    public async Task Next_on_the_choose_step_needs_a_mode_and_something_to_do()
    {
        var vm = await Open(ThreeGames());
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, vm.Step);
        Assert.False(vm.NextCommand.CanExecute(null));

        vm.Mode = ClientMode.AddOnly;
        Assert.False(vm.NextCommand.CanExecute(null));   // nothing to do yet

        vm.Mode = ClientMode.KeepSome;
        Assert.True(vm.NextCommand.CanExecute(null));
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Review, vm.Step);
    }

    [Fact]
    public async Task Back_keeps_the_choices()
    {
        var ff = Iso("SLUS_203.12", "FFX", file: "ffx.iso");
        var vm = await Open(Reading([ff, Iso("SCUS_973.99", "God of War")], Exam(names: [Fix(ff, "Final Fantasy X")],
            strays: [new StrayEntry("lixo.txt", 10, false, "Arquivo que não é de jogo nem do OPL.")])));
        Assert.False(vm.BackCommand.CanExecute(null));
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Fix, vm.Step);
        vm.NameFixes[0].Accept = true;
        vm.NameFixes[0].EditableTitle = "Final Fantasy 10";
        vm.StrayRows[0].Delete = true;
        await vm.NextCommand.ExecuteAsync(null);
        vm.Mode = ClientMode.KeepSome;
        vm.Keep[1].Checked = false;
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Review, vm.Step);

        vm.BackCommand.Execute(null);
        Assert.Equal(ClientStep.Choose, vm.Step);
        vm.BackCommand.Execute(null);
        Assert.Equal(ClientStep.Fix, vm.Step);
        vm.BackCommand.Execute(null);
        Assert.Equal(ClientStep.Read, vm.Step);

        Assert.True(vm.NameFixes[0].Accept);
        Assert.Equal("Final Fantasy 10", vm.NameFixes[0].EditableTitle);
        Assert.True(vm.StrayRows[0].Delete);
        Assert.Equal(ClientMode.KeepSome, vm.Mode);
        Assert.False(vm.Keep[1].Checked);
        Assert.Equal("Final Fantasy 10", vm.BuildChoices().Titles[StickExam.KeyOf(ff)]);
        Assert.Single(vm.BuildChoices().Kept);
    }

    [Fact]
    public async Task Back_from_the_choose_step_skips_the_fix_step_when_there_was_nothing_to_fix()
    {
        var vm = await Open(ThreeGames());
        await vm.NextCommand.ExecuteAsync(null);

        vm.BackCommand.Execute(null);

        Assert.Equal(ClientStep.Read, vm.Step);
    }

    [Fact]
    public async Task Build_choices_without_a_reading_is_refused()
    {
        var vm = Vm();

        var e = Assert.Throws<InvalidOperationException>(() => vm.BuildChoices());

        Assert.Contains("lido", e.Message);
        await vm.SetDriveAsync(null);
        Assert.Equal(ClientStep.Read, vm.Step);
        Assert.Null(vm.Reading);
    }

    // ---- the four steps and the "Escolher" screen ----

    private const string LibraryFolder = @"C:cervo-de-teste";

    private static LibraryGame LibGame(string name, string code, long size = Gib) =>
        new(Path.Combine(LibraryFolder, name + ".iso"), name, size, DateTime.UtcNow, new GameCode(code), DiscMedia.DVD, null);

    private async Task<ClientViewModel> AtChoose(StickReading reading, params LibraryGame[] library)
    {
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = library;
        var vm = await Open(reading);
        await vm.NextCommand.ExecuteAsync(null);
        if (vm.Step == ClientStep.Fix) await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, vm.Step);
        return vm;
    }

    [Fact]
    public async Task Steps_AreFour()
    {
        var ff = Iso("SLUS_203.12", "FFX", file: "ffx.iso");
        _backend.Settings = new AppSettings(LibraryFolder);
        _backend.Library = [LibGame("God Hand (USA)", "SLUS_212.60")];
        var vm = await Open(Reading([ff], Exam(names: [Fix(ff, "Final Fantasy X")])));
        Assert.Equal("Passo 1 de 4", vm.StepText);
        Assert.Equal(4, vm.StepItems.Count);

        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Fix, vm.Step);
        Assert.Equal("Passo 2 de 4", vm.StepText);

        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Choose, vm.Step);
        Assert.Equal("Passo 3 de 4", vm.StepText);
        Assert.Single(_backend.LibraryLoads);   // the library is read on entering "Escolher"

        vm.Mode = ClientMode.AddOnly;
        vm.Results.Single().IsChosen = true;
        await vm.NextCommand.ExecuteAsync(null);
        Assert.Equal(ClientStep.Review, vm.Step);
        Assert.Equal("Passo 4 de 4", vm.StepText);

        vm.BackCommand.Execute(null);
        Assert.Equal(ClientStep.Choose, vm.Step);
        vm.BackCommand.Execute(null);
        Assert.Equal(ClientStep.Fix, vm.Step);
    }

    [Fact]
    public async Task Nothing_to_fix_is_said_in_step_1_and_on_step_2()
    {
        // Teste real de 04/12: o passo 2 era pulado em silêncio e parecia defeito.
        var ff = Iso("SLUS_203.12", "FFX", file: "ffx.iso");
        var vm = await Open(Reading([ff], Exam()));

        Assert.Equal("Nada para arrumar neste pendrive. O Continuar vai direto para \"Escolher os jogos\".", vm.NothingToFixText);
        Assert.Equal("nada para arrumar", vm.StepItems[1].Note);
        Assert.All(new[] { 0, 2, 3 }, i => Assert.Null(vm.StepItems[i].Note));
    }

    [Fact]
    public async Task Something_to_fix_says_nothing_about_skipping()
    {
        var ff = Iso("SLUS_203.12", "FFX", file: "ffx.iso");
        var vm = await Open(Reading([ff], Exam(names: [Fix(ff, "Final Fantasy X")])));

        Assert.Null(vm.NothingToFixText);
        Assert.Null(vm.StepItems[1].Note);
    }

    [Fact]
    public async Task Choose_ProfileOnlyInKeepSome()
    {
        var vm = await AtChoose(ThreeGames(), LibGame("God Hand (USA)", "SLUS_212.60"));
        Assert.False(vm.ShowProfile);

        vm.Mode = ClientMode.AddOnly;
        Assert.False(vm.ShowProfile);

        vm.Mode = ClientMode.KeepSome;
        Assert.True(vm.ShowProfile);
        Assert.True(vm.NextCommand.CanExecute(null));

        vm.Mode = ClientMode.AddOnly;
        Assert.False(vm.ShowProfile);
    }

    [Fact]
    public async Task Choose_CannotContinue_WhenDoesNotFit()
    {
        var vm = await AtChoose(ThreeGames(), LibGame("Grande", "SLUS_212.60", 40 * Gib));
        vm.Mode = ClientMode.AddOnly;
        vm.Results.Single().IsChosen = true;

        Assert.False(vm.SpaceFits);
        Assert.False(vm.CanContinue);
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.StartsWith("Passa ", vm.SpaceText);

        vm.Results.Single().IsChosen = false;
        Assert.True(vm.SpaceFits);
    }

    [Fact]
    public async Task Choose_CannotContinue_WithoutMode()
    {
        var vm = await AtChoose(ThreeGames(), LibGame("God Hand (USA)", "SLUS_212.60"));
        vm.Results.Single().IsChosen = true;

        Assert.Null(vm.Mode);
        Assert.False(vm.NextCommand.CanExecute(null));

        vm.Mode = ClientMode.AddOnly;
        Assert.True(vm.NextCommand.CanExecute(null));
    }

    [Fact]
    public async Task Choose_SummaryUpdatesOnMark()
    {
        var vm = await AtChoose(ThreeGames(), LibGame("God of War II (USA)", "SCUS_974.81", (long)(4.3 * Gib)), LibGame("God Hand (USA)", "SLUS_212.60", Gib));
        vm.Mode = ClientMode.AddOnly;
        Assert.Equal("Entra nenhum · sai nenhum · ficam 3 jogos", vm.ChooseSummaryText);

        vm.Results.Single(r => r.Name == "God of War II (USA)").IsChosen = true;
        Assert.Equal("Entra 1 jogo (4,3 GB) · sai nenhum · ficam 3 jogos", vm.ChooseSummaryText);

        vm.Results.Single(r => r.Name == "God Hand (USA)").IsChosen = true;
        Assert.StartsWith("Entram 2 jogos (5,3 GB)", vm.ChooseSummaryText);

        vm.Mode = ClientMode.KeepSome;
        vm.Keep[0].Checked = false;
        Assert.Equal("Entram 2 jogos (5,3 GB) · sai 1 jogo (1,0 GB) · ficam 2 jogos", vm.ChooseSummaryText);
        Assert.StartsWith("Usados ", vm.SpaceText);
        Assert.InRange(vm.SpacePercent, 0, 100);
    }

    [Fact]
    public async Task KeepSome_game_without_code_says_why()
    {
        var noCode = Iso("SLUS_203.12", "Sem codigo", file: "sem.iso") with { Code = null };
        var gow = Iso("SCUS_973.99", "God of War");
        var vm = await Open(Reading([gow, noCode]));

        var row = vm.Keep.Single(k => k.Key == StickExam.KeyOf(noCode));
        Assert.Equal("Sem código: não pode ir para o backup e será apagado na formatação.", row.NoCodeReason);
        Assert.Equal(Strings.Client_KeepNoCode, row.NoCodeReason);
        Assert.Null(vm.Keep.Single(k => k.Key == StickExam.KeyOf(gow)).NoCodeReason);
    }

    private async Task<(ClientViewModel Vm, InstalledGame Stick, LibraryGame Lib)> ClashInKeepSome()
    {
        var stick = Iso("SLUS_209.99", "Tekken 5", file: "SLES_531.99.Tekken 5.iso"); // named with the code of another game
        var lib = LibGame("SLES_531.99.Tekken 5", "SLES_531.99");
        var vm = await AtChoose(Reading([stick, Iso("SCUS_973.99", "God of War")]), lib);
        vm.Mode = ClientMode.KeepSome;
        vm.Results.Single().IsChosen = true;
        Assert.Equal("Tekken 5 (SLES_531.99)", Assert.Single(vm.NameClashes).Title);
        return (vm, stick, lib);
    }

    [Fact]
    public async Task NameClash_row_goes_when_the_clash_goes_and_the_title_was_not_edited()
    {
        var (vm, stick, lib) = await ClashInKeepSome();

        vm.Keep.Single(k => k.Key == StickExam.KeyOf(stick)).Checked = false;   // the game it clashed with leaves

        Assert.Empty(vm.NameClashes);
        Assert.False(vm.BuildChoices().Titles.ContainsKey(lib.Path));
        Assert.Empty(vm.ChooseProblems);

        vm.Keep.Single(k => k.Key == StickExam.KeyOf(stick)).Checked = true;   // back: the suggestion comes back
        Assert.Equal("Tekken 5 (SLES_531.99)", Assert.Single(vm.NameClashes).Title);
    }

    [Fact]
    public async Task NameClash_row_with_an_edited_title_stays_when_the_clash_goes()
    {
        var (vm, stick, lib) = await ClashInKeepSome();
        vm.NameClashes[0].Title = "Tekken 5 Europa";

        vm.Keep.Single(k => k.Key == StickExam.KeyOf(stick)).Checked = false;

        Assert.Equal("Tekken 5 Europa", Assert.Single(vm.NameClashes).Title);
        Assert.Equal("Tekken 5 Europa", vm.BuildChoices().Titles[lib.Path]);
    }

    [Fact]
    public async Task NameClash_PrefilledSuggestion()
    {
        var stick = Iso("SLUS_209.99", "Tekken 5", file: "SLES_531.99.Tekken 5.iso"); // named with the code of another game
        var lib = LibGame("SLES_531.99.Tekken 5", "SLES_531.99");
        var vm = await AtChoose(Reading([stick]), lib);
        vm.Mode = ClientMode.AddOnly;
        Assert.Empty(vm.NameClashes);

        vm.Results.Single().IsChosen = true;

        var row = Assert.Single(vm.NameClashes);
        Assert.Equal(lib.Path, row.Path);
        Assert.Equal("SLES_531.99", row.Code);
        Assert.Equal("Tekken 5 (SLES_531.99)", row.Title);
        Assert.Equal("Tekken 5 (SLES_531.99)", vm.BuildChoices().Titles[lib.Path]);
        Assert.Empty(vm.ChooseProblems);
        Assert.True(vm.NextCommand.CanExecute(null));

        row.Title = "Tekken 5";   // the suggestion is wiped: the names clash again
        Assert.False(vm.NextCommand.CanExecute(null));
        Assert.Contains(vm.ChooseProblems, p => p.Contains("Já existe SLES_531.99.Tekken 5.iso neste pendrive. Mude o nome de um dos dois."));
        Assert.Equal("Tekken 5", Assert.Single(vm.NameClashes).Title);   // a new suggestion never overwrites an edit

        row.Title = "Tekken 5 Europa";
        Assert.True(vm.NextCommand.CanExecute(null));
        Assert.Empty(vm.ChooseProblems);

        vm.Results.Single().IsChosen = false;   // unmarked: its row goes
        Assert.Empty(vm.NameClashes);
        Assert.False(vm.BuildChoices().Titles.ContainsKey(lib.Path));
    }
}
