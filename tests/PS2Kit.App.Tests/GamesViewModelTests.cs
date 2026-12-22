using PS2Kit.App.Progress;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests;

public sealed class GamesViewModelTests
{
    // Never created: the Core rules only probe it (File.Exists), so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-app-tests-" + Guid.NewGuid().ToString("N"));
    private const long Free = 50L * 1024 * 1024 * 1024;

    private readonly FakeGamesBackend _backend = new();
    private readonly FakeArtService _art = new();
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();

    private readonly FakeOpticalDrives _optical = new();

    private GamesViewModel Vm() => new(_backend, _art, _drives, _dialogs, optical: _optical);

    private async Task<GamesViewModel> WithDrive(TargetFileSystem fs = TargetFileSystem.ExFat)
    {
        var target = new DriveTarget(Root, fs, Free);
        _drives.Targets[Root] = target;
        var vm = Vm();
        await vm.SetDriveAsync(target);
        return vm;
    }

    [Fact]
    public async Task Fat32_drive_turns_old_opl_on_by_default()
    {
        Assert.True((await WithDrive(TargetFileSystem.Fat32)).OldOpl);
        Assert.False((await WithDrive(TargetFileSystem.ExFat)).OldOpl);
    }

    [Fact]
    public async Task Drive_with_ul_cfg_turns_old_opl_on_by_default()
    {
        _drives.WithUlCfg.Add(Root);
        Assert.True((await WithDrive(TargetFileSystem.ExFat)).OldOpl);
    }

    [Fact]
    public async Task Lists_installed_games_with_storage_size_and_art()
    {
        _backend.OnDrive.Add(new InstalledGame(Sample.Code, "Final Fantasy X", GameStorage.IsoDvd, @"E:\DVD\a.iso",
            2_684_354_560, ["COV", "SCR"]));
        _backend.OnDrive.Add(new InstalledGame(new GameCode("SLES_545.55"), "PES 6", GameStorage.Ul, @"E:\ul.cfg", 1_073_741_824, []));
        var vm = await WithDrive();

        Assert.Equal(2, vm.Installed.Count);
        var ff = vm.Installed[0];
        Assert.Equal("SLUS_203.12", ff.Code);
        Assert.Equal("DVD", ff.StorageText);
        Assert.Equal("2,5 GB", ff.SizeText);
        Assert.Equal("2 de 8", ff.ArtText);
        Assert.Equal("ul", vm.Installed[1].StorageText);
        Assert.Equal("nenhuma", vm.Installed[1].ArtText);
    }

    [Fact]
    public async Task Pending_shows_problem_and_duplicate_warning()
    {
        _backend.ToPrepare.Add(Sample.Pending(duplicate: true));
        _backend.ToPrepare.Add(Sample.Broken());
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        Assert.Equal(2, vm.Pending.Count);
        Assert.Equal("Já existe um jogo com este código (SLUS_203.12)", vm.Pending[0].DuplicateWarning);
        Assert.Null(vm.Pending[0].Problem);
        Assert.True(vm.Pending[0].CanAdd);
        Assert.Equal("Este arquivo não é uma ISO.", vm.Pending[1].Problem);
        Assert.False(vm.Pending[1].CanAdd);
    }

    [Fact]
    public async Task Add_says_where_borrowed_art_came_from()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.Art = new ArtResult([ArtType.COV], [], []) { BorrowedFrom = "capas de Battle Stadium D.O.N. (SLPS_256.75)" };
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.Contains(string.Format(Format.Culture, Strings.Games_ArtBorrowed, "capas de Battle Stadium D.O.N. (SLPS_256.75)"),
            vm.Pending[0].Result);
    }

    [Fact]
    public async Task Add_says_when_the_art_was_made_for_the_mod()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.Art = new ArtResult([ArtType.COV], [], []) { MadeFor = "capas feitas para Mario no PS2, por Fulano" };
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.Contains(string.Format(Format.Culture, Strings.Games_ArtMadeFor, "capas feitas para Mario no PS2, por Fulano"),
            vm.Pending[0].Result);
        Assert.DoesNotContain("jogo original", vm.Pending[0].Result);
        Assert.Contains("dois cliques", Strings.Games_ArtMadeFor);
    }

    [Fact]
    public async Task Add_copies_only_items_without_problem_and_shows_results()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.ToPrepare.Add(Sample.Broken());
        _backend.Art = new ArtResult([ArtType.COV], [ArtType.BG], []);
        _backend.Warning = GameCopier.FragmentedWarning;
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        Assert.True(vm.AddToDriveCommand.CanExecute(null));
        await vm.AddToDriveCommand.ExecuteAsync(null);

        var added = Assert.Single(_backend.Added);
        Assert.Equal("Final Fantasy X", added.Game.Title);
        Assert.True(vm.Pending[0].IsDone);
        Assert.False(vm.Pending[0].ResultIsError);
        Assert.Contains(GameCopier.FragmentedWarning, vm.Pending[0].Result);
        Assert.Contains("Sem capa na base de artes: Fundo", vm.Pending[0].Result);
        Assert.DoesNotContain("internet", vm.Pending[0].Result);
        Assert.Null(vm.Pending[1].Result);
        Assert.False(vm.AddToDriveCommand.CanExecute(null)); // nothing left to add
    }

    [Fact]
    public async Task Edited_title_and_media_are_sent_to_the_copy()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        vm.Pending[0].Title = "Final Fantasy X (Traduzido)";
        vm.Pending[0].Media = DiscMedia.CD;

        await vm.AddToDriveCommand.ExecuteAsync(null);

        var g = Assert.Single(_backend.Added).Game;
        Assert.Equal("Final Fantasy X (Traduzido)", g.Title);
        Assert.Equal(DiscMedia.CD, g.Media);
    }

    [Fact]
    public async Task Empty_title_becomes_a_problem()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        vm.Pending[0].Title = "  ";
        Assert.Equal("Dê um nome ao jogo antes de copiar.", vm.Pending[0].Problem);
        Assert.False(vm.AddToDriveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Old_opl_switch_changes_mode_of_pending_games()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive(TargetFileSystem.Fat32);
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Equal(CopyMode.Ul, vm.Pending[0].Mode);
        Assert.Equal("Em partes (ul)", vm.Pending[0].ModeText);

        vm.OldOpl = false;
        Assert.Equal(CopyMode.WholeIso, vm.Pending[0].Mode);
        Assert.Equal("ISO inteira", vm.Pending[0].ModeText);
        await vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(_backend.Added).Game.OldOpl);
    }

    [Fact]
    public async Task The_how_to_write_buttons_change_games_already_in_the_list()
    {
        // Checked again after the real sticks of 18/12/2026: the rows follow the option chosen after them.
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Equal(CopyMode.WholeIso, vm.Pending[0].Mode);

        vm.OldOpl = true;
        Assert.Equal(CopyMode.Ul, vm.Pending[0].Mode);
        vm.Zso = true;
        Assert.Equal(CopyMode.Zso, vm.Pending[0].Mode);
        vm.WritesWhole = true;
        Assert.Equal(CopyMode.WholeIso, vm.Pending[0].Mode);
        Assert.Equal("ISO inteira", vm.Pending[0].ModeText);
    }

    [Fact]
    public async Task Not_enough_space_is_a_problem_before_copying()
    {
        _backend.ToPrepare.Add(Sample.Pending(size: 60L * 1024 * 1024 * 1024));
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.StartsWith("Falta espaço", vm.Pending[0].Problem);
        Assert.False(vm.AddToDriveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Copy_failure_with_disk_full_shows_what_to_do_on_the_row_and_the_details_open_the_error_window()
    {
        _backend.ToPrepare.Add(Sample.Pending("Jogo A", "SLUS_200.01"));
        _backend.FailWith = _ => new IOException("There is not enough space on the disk. (marca-jogo)", unchecked((int)0x80070070));
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        var row = vm.Pending[0];
        Assert.Equal($"{Strings.Games_CopyFailed} {Strings.Error_DoDiskFull}", row.Result);
        Assert.True(row.HasResultError);
        Assert.Empty(_dialogs.Errors);
        vm.ShowItemErrorCommand.Execute(row);
        var shown = Assert.Single(_dialogs.Errors);
        Assert.Equal(Strings.Error_DoDiskFull, shown.Do);
        Assert.Contains("marca-jogo", shown.Details);
        Assert.Contains("marca-jogo", TestErrorLog.Read());
    }

    [Fact]
    public async Task Failed_copy_shows_error_and_continues_with_next()
    {
        _backend.ToPrepare.Add(Sample.Pending("Jogo A", "SLUS_200.01"));
        _backend.ToPrepare.Add(Sample.Pending("Jogo B", "SLUS_200.02"));
        _backend.FailWith = g => g.Title == "Jogo A" ? new InvalidOperationException("Falta espaço: libere espaço.") : null;
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.True(vm.Pending[0].ResultIsError);
        // The Core wrote this one (InvalidOperationException from the game copier): its own text is the line.
        Assert.Contains(Strings.Games_CopyFailed, vm.Pending[0].Result);
        Assert.NotNull(vm.Pending[0].ResultError);
        Assert.Contains("libere espaço", vm.Pending[0].ResultError!.Details);
        Assert.False(vm.Pending[0].IsDone);
        Assert.True(vm.Pending[1].IsDone);
    }

    [Fact]
    public async Task Cancel_stops_the_queue()
    {
        _backend.ToPrepare.Add(Sample.Pending("Jogo A", "SLUS_200.01"));
        _backend.ToPrepare.Add(Sample.Pending("Jogo B", "SLUS_200.02"));
        _backend.FailWith = g => g.Title == "Jogo A" ? new OperationCanceledException() : null;
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.Equal("Cancelado.", vm.Pending[0].Result);
        Assert.Empty(_backend.Added);
        Assert.Null(vm.Pending[1].Result);
        Assert.False(vm.IsAdding);
    }

    [Fact]
    public async Task Cancel_during_art_step_keeps_the_copied_game_as_done()
    {
        _backend.ToPrepare.Add(Sample.Pending("Jogo A", "SLUS_200.01"));
        _backend.ToPrepare.Add(Sample.Pending("Jogo B", "SLUS_200.02"));
        var copied = Path.Combine(Root, "DVD", "SLUS_200.01.Jogo A.iso");
        _backend.FailWith = g =>
        {
            if (g.Title != "Jogo A") return null;
            // The ISO reached the drive, then the user cancelled while the art was downloading.
            Directory.CreateDirectory(Path.GetDirectoryName(copied)!);
            File.WriteAllText(copied, "iso");
            return new OperationCanceledException();
        };
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        try
        {
            await vm.AddToDriveCommand.ExecuteAsync(null);

            Assert.True(vm.Pending[0].IsDone);
            Assert.False(vm.Pending[0].ResultIsError);
            Assert.Equal("Jogo copiado; artes não gravadas.", vm.Pending[0].Result);
            Assert.DoesNotContain("não ficou no pendrive", vm.StatusMessage);
            Assert.Null(vm.Pending[1].Result); // the queue still stops
        }
        finally
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    [Fact]
    public async Task Manual_art_of_pending_game_replaces_automatic_pick()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _art.WithVariations(ArtType.SCR, "SCR", 7).WithVariations(ArtType.SCR2, "SCR", 7);
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        vm.OpenArtCommand.Execute(vm.Pending[0]);
        var picker = Assert.Single(_dialogs.OpenedPickers);
        await picker.LoadAsync();
        picker.Slot(ArtType.SCR).Index = 3;
        await picker.SaveCommand.ExecuteAsync(null);
        Assert.Empty(_art.Installs);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        var added = Assert.Single(_backend.Added);
        Assert.DoesNotContain(ArtType.SCR, added.EnabledArt);
        Assert.DoesNotContain(ArtType.SCR2, added.EnabledArt);
        Assert.Contains(ArtType.COV, added.EnabledArt);
        Assert.EndsWith("SCR_03.png", Assert.Single(_art.Installs)[ArtType.SCR].Source.ToString());
    }

    [Fact]
    public async Task Double_click_on_installed_game_opens_picker_for_the_drive()
    {
        _backend.OnDrive.Add(new InstalledGame(Sample.Code, "Final Fantasy X", GameStorage.IsoDvd, @"E:\DVD\a.iso", 1, []));
        _art.WithSingle(ArtType.COV);
        var vm = await WithDrive();

        vm.OpenArtCommand.Execute(vm.Installed[0]);
        var picker = Assert.Single(_dialogs.OpenedPickers);
        await picker.LoadAsync();
        await picker.SaveCommand.ExecuteAsync(null);

        Assert.Single(_art.Installs);
    }

    [Fact]
    public async Task Import_art_folder_copies_without_overwriting_and_rescans()
    {
        var vm = await WithDrive();
        _dialogs.Folders.Enqueue(@"C:\velho\ART");
        await vm.ImportArtFolderCommand.ExecuteAsync(null);
        Assert.Equal([(@"C:\velho\ART", Root, false)], _art.Imports);
        Assert.Contains("3", vm.StatusMessage);
    }

    [Fact]
    public async Task Same_drive_again_keeps_the_list_to_add_and_old_opl_choice()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive(TargetFileSystem.Fat32);
        await vm.AddPathsAsync([@"C:\isos"]);
        vm.OldOpl = false;

        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.Fat32, Free / 2));

        Assert.Single(vm.Pending);
        Assert.False(vm.OldOpl);
        Assert.Equal(Free / 2, vm.Target?.FreeBytes);
    }

    [Fact]
    public async Task Art_that_could_not_be_downloaded_asks_to_check_the_internet()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.Art = new ArtResult([], [ArtType.LAB], [ArtType.COV, ArtType.BG]);
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        await vm.AddToDriveCommand.ExecuteAsync(null);

        var result = vm.Pending[0].Result!;
        Assert.Contains("Sem capa na base de artes: Lombada", result);
        Assert.Contains("Não consegui baixar as artes: Frente, Fundo. Confira a internet", result);
        Assert.False(vm.Pending[0].ResultIsError);
    }

    [Fact]
    public async Task Boot_file_warning_is_shown_on_the_row_without_blocking()
    {
        var p = Sample.Pending();
        _backend.ToPrepare.Add(p with { Disc = p.Disc! with { BootElfFound = false } });
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        Assert.Equal("O arquivo de inicialização do jogo não foi encontrado na ISO; ela pode estar corrompida.", vm.Pending[0].Warning);
        Assert.True(vm.Pending[0].CanAdd);
    }

    [Fact]
    public async Task Refreshing_the_same_drive_while_reading_isos_keeps_them()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.PrepareGate = new TaskCompletionSource();
        var vm = await WithDrive();

        var reading = vm.AddPathsAsync([@"C:\isos"]);
        // The drive list was refreshed meanwhile: same root, new free space (a different DriveTarget).
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.ExFat, Free / 2));
        _backend.PrepareGate.SetResult();
        await reading;

        Assert.Single(vm.Pending);
        Assert.Equal(Free / 2, vm.Target?.FreeBytes);
    }

    [Fact]
    public async Task Reading_isos_can_be_cancelled()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.PrepareGate = new TaskCompletionSource();
        var vm = await WithDrive();
        Assert.False(vm.CancelPrepareCommand.CanExecute(null));

        var reading = vm.AddPathsAsync([@"C:\isos"]);
        Assert.True(vm.IsPreparing);
        Assert.True(Assert.Single(_backend.PrepareTokens).CanBeCanceled);
        Assert.True(vm.CancelPrepareCommand.CanExecute(null));
        vm.CancelPrepareCommand.Execute(null);
        await reading;

        Assert.False(vm.IsPreparing);
        Assert.Empty(vm.Pending);
        Assert.Equal("Leitura das ISOs cancelada.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task Installed_game_art_picker_waits_while_isos_are_read()
    {
        _backend.OnDrive.Add(new InstalledGame(Sample.Code, "Final Fantasy X", GameStorage.IsoDvd, @"E:\DVD\a.iso", 1, []));
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.PrepareGate = new TaskCompletionSource();
        var vm = await WithDrive();

        var reading = vm.AddPathsAsync([@"C:\isos"]);
        vm.OpenArtCommand.Execute(vm.Installed[0]);

        Assert.Empty(_dialogs.OpenedPickers);
        Assert.True(vm.StatusIsError);
        Assert.Equal("Espere terminar de ler as ISOs (ou cancele) para fazer isso.", vm.StatusMessage);
        _backend.PrepareGate.SetResult();
        await reading;
    }

    [Fact]
    public async Task With_the_ul_list_lost_the_parts_are_reported_but_cannot_be_deleted()
    {
        _backend.OrphanParts.Add(Path.Combine(Root, "ul.0A1B2C3D.SLUS_203.12.00"));
        _backend.UlListLost = true;
        var vm = await WithDrive();

        Assert.Contains("SLUS_203.12", vm.OrphanPartsMessage);
        Assert.Contains("sumiu", vm.OrphanPartsMessage);
        Assert.False(vm.CanOfferOrphanDelete);
        Assert.False(vm.DeleteOrphanPartsCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_question_names_the_games_and_warns_that_they_may_be_whole()
    {
        _backend.OrphanParts.Add(Path.Combine(Root, "ul.0A1B2C3D.SLUS_203.12.00"));
        _backend.OrphanParts.Add(Path.Combine(Root, "ul.0A1B2C3D.SLUS_203.12.01"));
        var vm = await WithDrive();

        Assert.True(vm.CanOfferOrphanDelete);
        _dialogs.Answers.Enqueue(false);
        await vm.DeleteOrphanPartsCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("SLUS_203.12 (2 arquivos)", question);
        Assert.Contains("sumiu da lista", question);
    }

    [Fact]
    public async Task Orphan_ul_parts_are_reported_and_deleted_only_after_confirmation()
    {
        _backend.OrphanParts.Add(Path.Combine(Root, "ul.0A1B2C3D.SLUS_203.12.00"));
        var vm = await WithDrive();

        Assert.Contains("1 arquivo(s)", vm.OrphanPartsMessage);
        Assert.True(vm.DeleteOrphanPartsCommand.CanExecute(null));

        _dialogs.Answers.Enqueue(false);
        await vm.DeleteOrphanPartsCommand.ExecuteAsync(null);
        Assert.Empty(_backend.OrphanDeletes);
        Assert.NotNull(vm.OrphanPartsMessage);

        _dialogs.Answers.Enqueue(true);
        await vm.DeleteOrphanPartsCommand.ExecuteAsync(null);
        Assert.Equal([Root], _backend.OrphanDeletes);
        Assert.Equal(2, _dialogs.Questions.Count);
        Assert.Null(vm.OrphanPartsMessage);
        Assert.False(vm.DeleteOrphanPartsCommand.CanExecute(null));
        Assert.Equal("1 arquivo(s) de sobra apagados.", vm.StatusMessage);
    }

    [Fact]
    public async Task Closing_during_a_copy_waits_for_the_queue_to_stop()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.AddGate = new TaskCompletionSource();
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);

        var queue = vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.True(vm.IsAdding);
        await vm.CancelAddingAndWaitAsync();

        Assert.True(queue.IsCompleted);
        Assert.False(vm.IsAdding);
        Assert.Empty(_backend.Added);
        Assert.Equal("Cancelado.", vm.Pending[0].Result);
    }

    [Fact]
    public async Task Nothing_to_do_without_a_drive()
    {
        var vm = Vm();
        await vm.SetDriveAsync(null);
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Empty(vm.Pending);
        Assert.False(vm.AddToDriveCommand.CanExecute(null));
        Assert.Contains("pendrive", vm.StatusMessage);
    }

    private static InstalledGame Iso(string file) =>
        new(Sample.Code, "x", GameStorage.IsoDvd, Path.Combine(Root, "DVD", file), 1, []);

    [Fact]
    public async Task Empty_drive_gets_the_code_in_the_names_on_fat32_and_exfat()
    {
        var fat = await WithDrive(TargetFileSystem.Fat32);
        Assert.False(fat.NewNames);
        Assert.Equal(IsoNaming.Old, fat.Target!.Naming);
        var ex = await WithDrive(TargetFileSystem.ExFat);
        Assert.False(ex.NewNames);
        Assert.Equal(IsoNaming.Old, ex.Target!.Naming);
    }

    [Fact]
    public async Task Games_without_the_code_on_the_drive_do_not_change_the_naming()
    {
        _backend.OnDrive.AddRange([Iso("A.iso"), Iso("B.iso"), Iso("SLUS_203.12.C.iso")]);
        Assert.False((await WithDrive(TargetFileSystem.ExFat)).NewNames);
        Assert.False((await WithDrive(TargetFileSystem.Fat32)).NewNames);
    }

    [Fact]
    public async Task Users_naming_choice_survives_a_refresh_of_the_same_drive()
    {
        var vm = await WithDrive(TargetFileSystem.ExFat);
        vm.NewNames = true;
        Assert.Equal(IsoNaming.New, vm.Target!.Naming);
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.ExFat, Free - 1));
        Assert.True(vm.NewNames);
        Assert.Equal(IsoNaming.New, vm.Target!.Naming);
    }

    // ---- Gravar como ZSO

    [Fact]
    public async Task Zso_and_old_opl_are_exclusive()
    {
        var vm = await WithDrive(TargetFileSystem.Fat32);
        Assert.True(vm.OldOpl);
        vm.Zso = true;
        Assert.False(vm.OldOpl);
        vm.OldOpl = true;
        Assert.False(vm.Zso);
        Assert.True(vm.OldOpl);
    }

    [Fact]
    public async Task The_way_of_writing_is_one_choice_of_three_and_only_the_chosen_one_is_explained()
    {
        var vm = await WithDrive();
        Assert.True(vm.WritesWhole);
        Assert.Equal(Strings.Games_HowWholeHint, vm.HowHint);
        Assert.Equal(Strings.Games_NameCodeHint, vm.NameHint);

        vm.Zso = true;
        Assert.False(vm.WritesWhole);
        Assert.Equal(Strings.Games_HowZsoHint, vm.HowHint);

        vm.OldOpl = true;
        Assert.False(vm.WritesWhole);
        Assert.Equal(Strings.Games_HowPartsHint, vm.HowHint);
        Assert.Equal(Strings.Games_NamePartsHint, vm.NameHint);

        vm.WritesWhole = true;
        Assert.False(vm.OldOpl || vm.Zso);

        vm.NewNames = true;
        Assert.False(vm.NamesWithCode);
        Assert.Equal(Strings.Games_NamePlainHint, vm.NameHint);
        vm.NamesWithCode = true;
        Assert.False(vm.NewNames);
    }

    [Fact]
    public async Task Choosing_another_drive_turns_zso_off()
    {
        var vm = await WithDrive();
        vm.Zso = true;
        var other = Path.Combine(Path.GetTempPath(), "ps2kit-other-" + Guid.NewGuid().ToString("N"));
        var target = new DriveTarget(other, TargetFileSystem.ExFat, Free);
        _drives.Targets[other] = target;
        await vm.SetDriveAsync(target);
        Assert.False(vm.Zso);
    }

    [Fact]
    public async Task Packages_left_out_of_a_folder_give_one_warning_line()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.SkippedPackages = 3;
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Single(vm.Pending); // the warning is not a game: nothing to copy, nothing counted
        Assert.Equal("3 pacotes desta pasta ficaram de fora porque não têm uma ISO de PS2 dentro. " +
                     "Se algum for jogo de PS2, extraia e escolha o arquivo de dentro.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task One_package_left_out_is_said_in_the_singular()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.SkippedPackages = 1;
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Equal("1 pacote desta pasta ficou de fora porque não tem uma ISO de PS2 dentro. " +
                     "Se for jogo de PS2, extraia e escolha o arquivo de dentro.", vm.StatusMessage);
    }

    [Fact]
    public async Task Without_packages_left_out_no_warning_appears()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Null(vm.StatusMessage);
    }

    [Fact]
    public async Task Nothing_found_also_says_how_many_packages_were_left_out()
    {
        _backend.SkippedPackages = 2;
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Empty(vm.Pending);
        Assert.StartsWith("Nenhuma ISO nova encontrada.", vm.StatusMessage);
        Assert.EndsWith("2 pacotes desta pasta ficaram de fora porque não têm uma ISO de PS2 dentro. " +
                        "Se algum for jogo de PS2, extraia e escolha o arquivo de dentro.", vm.StatusMessage);
    }

    [Fact]
    public async Task Prepare_passes_zso_to_backend()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        vm.Zso = true;
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.True(Assert.Single(_backend.PrepareZso));
        Assert.False(Assert.Single(_backend.PrepareOldOpl));
        Assert.Equal(CopyMode.Zso, vm.Pending[0].Mode);
        Assert.Equal("ZSO (comprimido)", vm.Pending[0].ModeText);
    }

    [Fact]
    public async Task Zso_switch_revalidates_pending_games_and_the_copy_carries_it()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"C:\isos"]);
        Assert.Equal(CopyMode.WholeIso, vm.Pending[0].Mode);
        vm.Zso = true;
        Assert.Equal(CopyMode.Zso, vm.Pending[0].Mode);
        await vm.AddToDriveCommand.ExecuteAsync(null);
        var sent = Assert.Single(_backend.Added).Game;
        Assert.True(sent.Zso);
        Assert.Equal(CopyMode.Zso, sent.Mode);
    }

    [Fact]
    public async Task Zso_game_too_large_for_fat32_shows_its_own_message_not_a_generic_failure()
    {
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.FailWith = _ => new PS2Kit.Core.Zso.ZsoTooLargeException();
        var vm = await WithDrive(TargetFileSystem.Fat32);
        vm.Zso = true;
        await vm.AddPathsAsync([@"C:\isos"]);
        await vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.StartsWith("Este jogo comprimido ainda passa de 4 GB", vm.Pending[0].Result);
        Assert.DoesNotContain("Não consegui copiar", vm.Pending[0].Result);
    }

    [Fact]
    public async Task Zso_checks_the_zso_name_for_an_existing_file()
    {
        // Cancelled after the copy finished (art step): the game is on the drive as .zso, so the row counts as copied.
        var vm = await WithDrive();
        var zsoPath = vm.Target!.GamePath(Sample.Disc(), "Final Fantasy X", CopyMode.Zso);
        Directory.CreateDirectory(Path.GetDirectoryName(zsoPath)!);
        try
        {
            _backend.ToPrepare.Add(Sample.Pending());
            _backend.FailWith = _ =>
            {
                File.WriteAllBytes(zsoPath, [1]);
                return new OperationCanceledException();
            };
            vm.Zso = true;
            await vm.AddPathsAsync([@"C:\isos"]);
            await vm.AddToDriveCommand.ExecuteAsync(null);
            Assert.True(vm.Pending[0].IsDone);
            Assert.Equal("Jogo copiado; artes não gravadas.", vm.Pending[0].Result);
        }
        finally
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    [Fact]
    public async Task Disc_read_failure_during_copy_shows_the_disc_message_as_is()
    {
        const string msg = "Não consegui ler o disco do leitor E:. Limpe o disco e tente de novo, ou use uma ISO.";
        _backend.ToPrepare.Add(Sample.Pending());
        _backend.FailWith = _ => new DiscReadException("E:", null);
        var vm = await WithDrive();
        await vm.AddPathsAsync([@"\\.\E:"]);
        await vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.Equal(msg, vm.Pending[0].Result);
        Assert.True(vm.Pending[0].ResultIsError);
    }

    [Fact]
    public async Task Read_from_drive_without_drives_shows_message()
    {
        var vm = await WithDrive();
        await vm.ReadFromDiscCommand.ExecuteAsync(null);
        Assert.Equal("Este computador não tem leitor de CD/DVD.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.Empty(_backend.PreparePaths);
    }

    [Fact]
    public async Task Read_from_drive_without_disc_shows_message()
    {
        _optical.Drives.Add(new OpticalDrive("E:", "", false));
        var vm = await WithDrive();
        await vm.ReadFromDiscCommand.ExecuteAsync(null);
        Assert.Equal("Coloque o disco no leitor e tente de novo.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
        Assert.Empty(_backend.PreparePaths);
    }

    [Fact]
    public async Task Read_from_single_drive_prepares_it()
    {
        _optical.Drives.Add(new OpticalDrive("E:", "FFX", true));
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        await vm.ReadFromDiscCommand.ExecuteAsync(null);
        Assert.Equal([@"\\.\E:"],Assert.Single(_backend.PreparePaths));
        Assert.Empty(_dialogs.OpticalOffered);
        Assert.Single(vm.Pending);
    }

    [Fact]
    public async Task Read_from_several_drives_asks_which_one()
    {
        _optical.Drives.Add(new OpticalDrive("E:", "A", true));
        _optical.Drives.Add(new OpticalDrive("F:", "B", true));
        _optical.Drives.Add(new OpticalDrive("G:", "", false));
        _dialogs.OpticalPicks.Enqueue(new OpticalDrive("F:", "B", true));
        _backend.ToPrepare.Add(Sample.Pending());
        var vm = await WithDrive();
        await vm.ReadFromDiscCommand.ExecuteAsync(null);
        Assert.Equal(["E:", "F:"], Assert.Single(_dialogs.OpticalOffered).Select(d => d.Letter));
        Assert.Equal([@"\\.\F:"],Assert.Single(_backend.PreparePaths));
    }

    [Fact]
    public async Task Read_from_several_drives_cancelled_does_nothing()
    {
        _optical.Drives.Add(new OpticalDrive("E:", "A", true));
        _optical.Drives.Add(new OpticalDrive("F:", "B", true));
        var vm = await WithDrive();
        await vm.ReadFromDiscCommand.ExecuteAsync(null);
        Assert.Empty(_backend.PreparePaths);
    }

    [Fact]
    public void Read_from_drive_needs_a_drive_like_add_files()
    {
        var vm = Vm();
        Assert.False(vm.ReadFromDiscCommand.CanExecute(null));
        Assert.Equal(vm.AddFilesCommand.CanExecute(null), vm.ReadFromDiscCommand.CanExecute(null));
    }

    // ---- the queue: "Jogo x de y", the bar of the whole queue, the taskbar


    [Fact]
    public async Task Queue_of_three_games_says_which_one_and_how_much_of_the_whole_queue()
    {
        var taskbar = new FakeTaskbar();
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs, optical: _optical, taskbar: taskbar);
        await vm.SetDriveAsync(target);
        _backend.ToPrepare.Add(Sample.Pending("Um", "SLUS_000.01", size: 1_000_000_000));
        _backend.ToPrepare.Add(Sample.Pending("Dois", "SLUS_000.02", size: 1_000_000_000));
        _backend.ToPrepare.Add(Sample.Pending("Tres", "SLUS_000.03", size: 2_000_000_000));
        await vm.AddPathsAsync([@"C:\isos"]);

        taskbar.Calls.Clear();   // what the reading of the ISOs told it is not the queue's
        var seen = new List<(string? Text, double Queue)>();
        _backend.OnAdd = async (game, progress, _) =>
        {
            // Half of this game is copied: the screen has to show where the whole queue is.
            progress.Report(new CopyProgress(game.Disc!.SizeBytes / 2, game.Disc.SizeBytes, 1_000_000, "Copiando"));
            await Waiting.Until(() => vm.QueueProgress > 0 && Math.Abs(vm.QueueProgress - ExpectedAt(game.Title)) < 1e-9);
            seen.Add((vm.QueueText, vm.QueueProgress));
        };

        await vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.Equal(["Jogo 1 de 3", "Jogo 2 de 3", "Jogo 3 de 3"], seen.Select(x => x.Text ?? "").ToArray());
        Assert.Equal([0.125, 0.375, 0.75], seen.Select(x => x.Queue).ToArray());   // (0.5)/4, (1+0.5)/4, (2+1)/4 of 4 GB
        Assert.Null(vm.QueueText);
        Assert.Equal(0, vm.QueueProgress);
        Assert.False(vm.HasProgress);
        Assert.Equal(TaskbarState.Normal, taskbar.Calls.First().State);
        Assert.Equal(TaskbarState.None, taskbar.Last);
        Assert.Contains(taskbar.Calls, c => c.State == TaskbarState.Normal && Math.Abs(c.Value - 0.375) < 1e-9);

        static double ExpectedAt(string title) => title switch { "Um" => 0.125, "Dois" => 0.375, _ => 0.75 };
    }

    [Fact]
    public async Task A_game_that_fails_in_the_queue_turns_the_taskbar_red()
    {
        var taskbar = new FakeTaskbar();
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs, optical: _optical, taskbar: taskbar);
        await vm.SetDriveAsync(target);
        _backend.ToPrepare.Add(Sample.Pending("Um", "SLUS_000.01"));
        await vm.AddPathsAsync([@"C:\isos"]);
        _backend.FailWith = _ => new IOException("disco cheio");

        await vm.AddToDriveCommand.ExecuteAsync(null);

        Assert.Contains(taskbar.Calls, c => c.State == TaskbarState.Error);
    }

    [Fact]
    public async Task Reading_isos_shows_a_moving_bar_that_says_what_it_does()
    {
        var taskbar = new FakeTaskbar();
        var target = new DriveTarget(Root, TargetFileSystem.ExFat, Free);
        _drives.Targets[Root] = target;
        var vm = new GamesViewModel(_backend, _art, _drives, _dialogs, optical: _optical, taskbar: taskbar);
        await vm.SetDriveAsync(target);
        _backend.PrepareGate = new TaskCompletionSource();

        var reading = vm.AddPathsAsync([@"C:\isos"]);

        Assert.True(vm.HasProgress);
        Assert.True(vm.IsProgressIndeterminate);
        Assert.Equal(Strings.Games_Reading, vm.ProgressText);
        Assert.Equal(TaskbarState.Indeterminate, taskbar.Last);

        _backend.PrepareGate.SetResult();
        await reading;
        Assert.False(vm.HasProgress);
        Assert.Equal(TaskbarState.None, taskbar.Last);
    }

    private static PendingGameViewModel Row(SourceKind source, string path, string? problem = null)
    {
        var disc = problem is null ? new DiscInfo(new GameCode("SLUS_203.12"), DiscMedia.DVD, 4096, true, path, source) : null;
        return new PendingGameViewModel(new PendingGame(path, disc, "Jogo", DiscMedia.DVD, CopyMode.WholeIso, problem, null), _ => { });
    }

    [Fact]
    public void A_game_from_a_package_says_it_is_read_from_there()
    {
        Assert.Equal("A ISO será lida direto do pacote, sem extrair neste computador.", Row(SourceKind.Package, "C:\\x\\jogo.7z").SourceNote);
    }

    [Theory]
    [InlineData(SourceKind.Iso, "jogo.iso")]
    [InlineData(SourceKind.Zso, "jogo.zso")]
    [InlineData(SourceKind.Cso, "jogo.cso")]
    [InlineData(SourceKind.BinCue, "jogo.cue")]
    public void Other_sources_have_no_note(SourceKind source, string file) => Assert.Null(Row(source, file).SourceNote);

    [Fact]
    public void A_package_with_a_problem_shows_the_problem_not_the_note()
    {
        var row = Row(SourceKind.Package, "jogo.zip", "Este pacote tem senha. Extraia-o com a senha e escolha a ISO.");
        Assert.Null(row.SourceNote);
        Assert.Equal("Este pacote tem senha. Extraia-o com a senha e escolha a ISO.", row.Problem);
    }
}
