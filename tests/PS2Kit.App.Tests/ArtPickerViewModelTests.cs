using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Art;

namespace PS2Kit.App.Tests;

public sealed class ArtPickerViewModelTests
{
    private const string Drive = @"X:\nodrive";
    private readonly FakeDialogs _dialogs = new();

    private async Task<ArtPickerViewModel> Installed(FakeArtService art)
    {
        var vm = ArtPickerViewModel.ForInstalled(art, _dialogs, Sample.Code, "Final Fantasy X", Drive);
        await vm.LoadAsync();
        return vm;
    }

    // E-07: "no internet" is not "no art for this game".
    [Fact]
    public async Task No_art_and_no_internet_are_told_apart()
    {
        var none = await Installed(new FakeArtService());
        Assert.Equal(Strings.Art_NoneFound, none.Message);

        var offline = new FakeArtService();
        offline.Unreachable.Add(ArtType.COV);
        Assert.Equal(Strings.Art_Offline, (await Installed(offline)).Message);

        var partly = new FakeArtService().WithSingle(ArtType.COV);
        partly.Unreachable.Add(ArtType.BG);
        Assert.Equal(Strings.Art_SomeUnchecked, (await Installed(partly)).Message);

        Assert.Null((await Installed(new FakeArtService().WithSingle(ArtType.COV))).Message);
    }

    [Fact]
    public async Task A_search_that_fails_is_recorded_and_the_window_still_opens()
    {
        var vm = await Installed(new FakeArtService { OptionsError = new InvalidOperationException("marca-procurar-artes") });

        Assert.Equal(Strings.Art_SearchFailed, vm.Message);
        Assert.False(vm.IsLoading);
        Assert.NotEmpty(vm.Slots);
        Assert.Contains("marca-procurar-artes", PS2Kit.App.Tests.Fakes.TestErrorLog.Read());
    }

    // E-20: closing the window while it saves cancels the save, but part of the art may already be on the stick.
    [Fact]
    public async Task Closing_while_saving_still_tells_the_lists_to_refresh()
    {
        var art = new FakeArtService().WithSingle(ArtType.COV);
        art.InstallGate = new TaskCompletionSource();
        var vm = await Installed(art);
        var saved = 0;
        var closed = 0;
        vm.Saved += (_, _) => saved++;
        vm.CloseRequested += (_, _) => closed++;

        var saving = vm.SaveCommand.ExecuteAsync(null);
        await Waiting.Until(() => art.Installs.Count == 1);
        vm.Cancel();   // what the window does when it closes
        await saving;

        Assert.Equal(1, saved);
        Assert.Equal(0, closed);
        vm.Cancel();   // a second call (the source is already disposed) does nothing
    }

    [Fact]
    public async Task Next_wraps_and_caption_updates()
    {
        var vm = await Installed(new FakeArtService().WithVariations(ArtType.SCR, "SCR", 7));
        var scr = vm.Slot(ArtType.SCR);
        scr.Index = 6;
        Assert.Equal("7 de 7", scr.Caption);
        scr.Next.Execute(null);
        Assert.Equal(0, scr.Index);
        Assert.Equal("1 de 7", scr.Caption);
    }

    [Fact]
    public async Task Previous_wraps_to_the_last_option()
    {
        var vm = await Installed(new FakeArtService().WithVariations(ArtType.BG, "BG", 3));
        var bg = vm.Slot(ArtType.BG);
        Assert.Equal(0, bg.Index);
        bg.Previous.Execute(null);
        Assert.Equal(2, bg.Index);
        Assert.Equal("3 de 3", bg.Caption);
    }

    [Fact]
    public async Task Arrows_disabled_with_single_option()
    {
        var vm = await Installed(new FakeArtService().WithSingle(ArtType.COV));
        var cov = vm.Slot(ArtType.COV);
        Assert.Equal(1, cov.Count);
        Assert.False(cov.Previous.CanExecute(null));
        Assert.False(cov.Next.CanExecute(null));
        Assert.Equal("1 de 1", cov.Caption);

        var empty = vm.Slot(ArtType.LGO);
        Assert.Equal(0, empty.Count);
        Assert.False(empty.Next.CanExecute(null));
        Assert.Equal("sem arte", empty.Caption);
        Assert.Null(empty.PreviewPath);
    }

    [Fact]
    public async Task Has_one_slot_per_art_type_in_spec_order()
    {
        var vm = await Installed(new FakeArtService());
        Assert.Equal(
            [ArtType.COV, ArtType.COV2, ArtType.LAB, ArtType.ICO, ArtType.LGO, ArtType.SCR, ArtType.SCR2, ArtType.BG],
            vm.Slots.Select(s => s.Slot));
        Assert.Equal("Frente", vm.Slot(ArtType.COV).Label);
        Assert.Equal("Tela 2", vm.Slot(ArtType.SCR2).Label);
    }

    [Fact]
    public async Task Second_screen_starts_on_a_different_screenshot()
    {
        var vm = await Installed(new FakeArtService()
            .WithVariations(ArtType.SCR, "SCR", 4).WithVariations(ArtType.SCR2, "SCR", 4));
        Assert.Equal(0, vm.Slot(ArtType.SCR).Index);
        Assert.Equal(1, vm.Slot(ArtType.SCR2).Index);
    }

    [Fact]
    public async Task Save_installs_chosen_variations()
    {
        var art = new FakeArtService()
            .WithVariations(ArtType.SCR, "SCR", 7).WithVariations(ArtType.SCR2, "SCR", 7).WithSingle(ArtType.COV);
        var vm = await Installed(art);
        var closed = false;
        vm.CloseRequested += (_, _) => closed = true;

        vm.Slot(ArtType.SCR).Index = 2;
        vm.Slot(ArtType.SCR2).Index = 5;
        await vm.SaveCommand.ExecuteAsync(null);

        var chosen = Assert.Single(art.Installs);
        Assert.EndsWith("SCR_02.png", chosen[ArtType.SCR].Source.ToString());
        Assert.EndsWith("SCR_05.png", chosen[ArtType.SCR2].Source.ToString());
        Assert.EndsWith("COV.png", chosen[ArtType.COV].Source.ToString());
        Assert.False(chosen.ContainsKey(ArtType.BG));
        Assert.True(closed);
    }

    [Fact]
    public async Task Same_screenshot_on_both_screens_asks_before_saving()
    {
        var art = new FakeArtService().WithVariations(ArtType.SCR, "SCR", 7).WithVariations(ArtType.SCR2, "SCR", 7);
        var vm = await Installed(art);
        vm.Slot(ArtType.SCR).Index = 1;
        vm.Slot(ArtType.SCR2).Index = 1;

        _dialogs.Answers.Enqueue(false);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Contains("mesma imagem", Assert.Single(_dialogs.Questions));
        Assert.Empty(art.Installs);

        _dialogs.Answers.Enqueue(true);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Single(art.Installs);
    }

    [Fact]
    public async Task Drive_screen_identical_to_the_chosen_option_also_asks()
    {
        // Caso real (Tekken 5, 01/12/2026): Tela 2 ficou na imagem do pendrive, que é a mesma da opção 2 da Tela 1.
        var dir = Directory.CreateTempSubdirectory("ps2kit-scr-").FullName;
        try
        {
            var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
            var cached = Path.Combine(dir, "SCR_01.png");
            var onDrive = Path.Combine(dir, "SLUS_203.12_SCR2.png");
            File.WriteAllBytes(cached, bytes);
            File.WriteAllBytes(onDrive, bytes);
            var art = new FakeArtService().WithVariations(ArtType.SCR2, "SCR", 2);
            art.Options[ArtType.SCR] = [FakeArtService.Option(ArtType.SCR, "SCR_00"), new ArtOption(ArtType.SCR, new Uri(FakeArtService.Base + "SCR_01.png"), cached)];
            art.OnDrive[ArtType.SCR2] = onDrive;
            var vm = await Installed(art);
            vm.Slot(ArtType.SCR).Index = 1;
            await vm.Slot(ArtType.SCR).PreviewLoad;
            Assert.Equal(-1, vm.Slot(ArtType.SCR2).Index);

            Assert.True(vm.ScreensLookTheSame());
            vm.Slot(ArtType.SCR).Index = 0;
            await vm.Slot(ArtType.SCR).PreviewLoad;
            Assert.False(vm.ScreensLookTheSame());
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public async Task Art_already_on_drive_is_kept_unless_changed()
    {
        var art = new FakeArtService().WithSingle(ArtType.COV).WithVariations(ArtType.BG, "BG", 3);
        art.OnDrive[ArtType.COV] = @"E:\ART\SLUS_203.12_COV.jpg";
        art.OnDrive[ArtType.BG] = @"E:\ART\SLUS_203.12_BG.png";
        var vm = await Installed(art);

        var cov = vm.Slot(ArtType.COV);
        Assert.Equal("no pendrive · 1 opção", cov.Caption);
        Assert.Equal(@"E:\ART\SLUS_203.12_COV.jpg", cov.PreviewPath);
        Assert.True(cov.Next.CanExecute(null)); // current + 1 option: can switch to the downloaded one

        vm.Slot(ArtType.BG).Next.Execute(null);
        Assert.Equal("1 de 3", vm.Slot(ArtType.BG).Caption);
        await vm.SaveCommand.ExecuteAsync(null);

        var chosen = Assert.Single(art.Installs);
        Assert.False(chosen.ContainsKey(ArtType.COV));
        Assert.EndsWith("BG_00.png", chosen[ArtType.BG].Source.ToString());
    }

    [Fact]
    public async Task Extra_position_caption_tells_how_many_options_exist()
    {
        var art = new FakeArtService().WithVariations(ArtType.BG, "BG", 3).WithSingle(ArtType.COV);
        art.OnDrive[ArtType.BG] = @"X:\ART\SLUS_203.12_BG.png";
        art.OnDrive[ArtType.COV] = @"X:\ART\SLUS_203.12_COV.png";
        art.OnDrive[ArtType.LGO] = @"X:\ART\SLUS_203.12_LGO.png";
        var vm = await Installed(art);

        Assert.Equal("no pendrive · 3 opções", vm.Slot(ArtType.BG).Caption);
        Assert.Equal("no pendrive · 1 opção", vm.Slot(ArtType.COV).Caption);
        Assert.Equal("no pendrive", vm.Slot(ArtType.LGO).Caption);

        _dialogs.Images.Enqueue(@"C:\fotos\fundo.png");
        vm.Slot(ArtType.BG).PickLocal.Execute(null);
        Assert.Equal("do computador · 3 opções", vm.Slot(ArtType.BG).Caption);
    }

    [Fact]
    public async Task Preview_is_fetched_lazily_for_the_shown_option()
    {
        var art = new FakeArtService().WithVariations(ArtType.BG, "BG", 3);
        var vm = await Installed(art);
        var bg = vm.Slot(ArtType.BG);
        Assert.Equal(@"C:\cache\BG_00.png", bg.PreviewPath);
        Assert.Single(art.PreviewRequests, o => o.Slot == ArtType.BG);

        bg.Next.Execute(null);
        await bg.PreviewLoad;
        Assert.Equal(@"C:\cache\BG_01.png", bg.PreviewPath);
        Assert.Equal(2, art.PreviewRequests.Count(o => o.Slot == ArtType.BG));
    }

    [Fact]
    public async Task Image_from_computer_is_installed_on_save()
    {
        var art = new FakeArtService().WithSingle(ArtType.COV);
        var vm = await Installed(art);
        _dialogs.Images.Enqueue(@"C:\fotos\capa.jpg");

        vm.Slot(ArtType.LGO).PickLocal.Execute(null);
        Assert.Equal("do computador", vm.Slot(ArtType.LGO).Caption);
        Assert.Equal(@"C:\fotos\capa.jpg", vm.Slot(ArtType.LGO).PreviewPath);
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal([(ArtType.LGO, @"C:\fotos\capa.jpg")], art.LocalInstalls);
        Assert.False(Assert.Single(art.Installs).ContainsKey(ArtType.LGO));
    }

    // ---- image of the computer: the preview shows what goes to the stick

    [Fact]
    public async Task Local_image_shows_the_adjusted_preview()
    {
        var art = new FakeArtService { LocalConversion = new ArtConversion(140, 200, ArtFit.Cropped) };
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        _dialogs.Images.Enqueue(@"C:\fotos\foto.jpg");

        cov.PickLocal.Execute(null);
        await cov.PreviewLoad;

        Assert.Equal(FakeArtService.AdjustedPreview(ArtType.COV), cov.PreviewPath);
        Assert.Equal(@"C:\fotos\foto.jpg", cov.LocalPath);
        Assert.Null(cov.PreviewError);
        Assert.False(cov.IsLoadingPreview);
        Assert.Equal([(ArtType.COV, @"C:\fotos\foto.jpg")], art.Prepares);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal([(ArtType.COV, @"C:\fotos\foto.jpg")], art.LocalInstalls);   // the stick gets it made from the original
    }

    [Theory]
    [InlineData(ArtFit.Untouched, "do computador")]
    [InlineData(ArtFit.Resized, "do computador, ajustada para 140 × 200")]
    [InlineData(ArtFit.Cropped, "do computador, ajustada para 140 × 200 (cortei as beiradas)")]
    [InlineData(ArtFit.Padded, "do computador, ajustada para 140 × 200 (com faixas nas bordas)")]
    public async Task Caption_says_size_and_what_was_done(ArtFit fit, string caption)
    {
        var art = new FakeArtService { LocalConversion = new ArtConversion(140, 200, fit) };
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        _dialogs.Images.Enqueue(@"C:\fotos\foto.jpg");

        cov.PickLocal.Execute(null);
        await cov.PreviewLoad;

        Assert.Equal(caption, cov.Caption);
    }

    [Fact]
    public async Task Refused_image_shows_the_reason_and_is_not_selected()
    {
        var art = new FakeArtService { PrepareError = new ArtConvertException(Strings.Art_LocalNotImage) };
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        _dialogs.Images.Enqueue(@"C:\fotos\texto.jpg");

        cov.PickLocal.Execute(null);
        await cov.PreviewLoad;

        Assert.Equal(Strings.Art_LocalNotImage, cov.PreviewError);
        Assert.False(cov.ShowsLocal);
        Assert.Null(cov.LocalPath);
        Assert.Null(cov.PreviewPath);
        Assert.False(cov.IsLoadingPreview);
    }

    [Fact]
    public async Task Image_that_cannot_be_read_says_to_check_the_folder()
    {
        var art = new FakeArtService { PrepareError = new FileNotFoundException("sumiu") };
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        _dialogs.Images.Enqueue(@"C:\fotos\sumiu.jpg");

        cov.PickLocal.Execute(null);
        await cov.PreviewLoad;

        Assert.Equal(Strings.Art_LocalUnreadable, cov.PreviewError);
        Assert.Null(cov.LocalPath);
    }

    [Fact]
    public async Task Refused_image_keeps_the_art_of_the_stick()
    {
        var art = new FakeArtService { PrepareError = new ArtConvertException(Strings.Art_LocalDamaged) };
        art.OnDrive[ArtType.COV] = @"X:\ART\SLUS_203.12_COV.png";
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        _dialogs.Images.Enqueue(@"C:\fotos\estragada.png");

        cov.PickLocal.Execute(null);
        await cov.PreviewLoad;

        var selection = vm.CurrentSelection();
        Assert.False(selection.LocalImages.ContainsKey(ArtType.COV));
        Assert.False(selection.Chosen.ContainsKey(ArtType.COV));
        Assert.DoesNotContain(ArtType.COV, selection.Deleted ?? new HashSet<ArtType>());
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Empty(art.LocalInstalls);
        Assert.Empty(art.Deletes);
    }

    [Fact]
    public async Task Late_preview_is_ignored_after_moving_on()
    {
        var art = new FakeArtService { LocalConversion = new ArtConversion(140, 200, ArtFit.Resized) }.WithVariations(ArtType.COV, "COV", 2);
        art.PrepareGate = new TaskCompletionSource();
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        _dialogs.Images.Enqueue(@"C:\fotos\foto.jpg");

        cov.PickLocal.Execute(null);
        Assert.True(cov.IsLoadingPreview);
        Assert.Null(cov.PreviewPath);
        var late = cov.PreviewLoad;
        cov.Next.Execute(null);
        await cov.PreviewLoad;
        var shown = cov.PreviewPath;

        art.PrepareGate.SetResult();
        await late;
        Assert.Equal(shown, cov.PreviewPath);
        Assert.Equal(@"C:\cache\COV_00.png", shown);

        // Back on the image of the computer: the preview already made is shown, not made again.
        cov.Previous.Execute(null);
        await cov.PreviewLoad;
        Assert.Equal(FakeArtService.AdjustedPreview(ArtType.COV), cov.PreviewPath);
        Assert.Single(art.Prepares);
    }

    [Fact]
    public async Task Failed_download_keeps_window_open_with_message()
    {
        var art = new FakeArtService().WithSingle(ArtType.COV);
        art.FailInstall.Add(ArtType.COV);
        var vm = await Installed(art);
        var closed = false;
        vm.CloseRequested += (_, _) => closed = true;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(closed);
        Assert.Contains("Frente", vm.Message);
        Assert.Contains("internet", vm.Message);
    }

    [Fact]
    public async Task Pending_game_saves_choice_without_touching_drive_and_restores_it()
    {
        var art = new FakeArtService().WithVariations(ArtType.SCR, "SCR", 7);
        ArtSelection? saved = null;
        var vm = ArtPickerViewModel.ForPending(art, _dialogs, Sample.Code, "Final Fantasy X", null, s => saved = s);
        await vm.LoadAsync();
        vm.Slot(ArtType.SCR).Index = 4;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Empty(art.Installs);
        Assert.NotNull(saved);
        Assert.EndsWith("SCR_04.png", saved.Chosen[ArtType.SCR].Source.ToString());

        var again = ArtPickerViewModel.ForPending(art, _dialogs, Sample.Code, "Final Fantasy X", saved, _ => { });
        await again.LoadAsync();
        Assert.Equal(4, again.Slot(ArtType.SCR).Index);
    }

    [Fact]
    public async Task Delete_marks_the_slot_and_save_deletes_it()
    {
        var art = new FakeArtService();
        art.OnDrive[ArtType.COV] = @"X:\ART\SLUS_203.12_COV.png";
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);

        Assert.True(cov.Delete.CanExecute(null));
        cov.Delete.Execute(null);
        Assert.True(cov.IsMarkedForDelete);
        Assert.Equal("será apagada ao salvar", cov.Caption);
        Assert.Null(cov.PreviewPath);

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal([("SLUS_203.12", ArtType.COV)], art.Deletes);
        Assert.Empty(art.Installs);
        Assert.Empty(art.LocalInstalls);
    }

    [Fact]
    public async Task Picking_another_image_undoes_the_delete()
    {
        var art = new FakeArtService().WithVariations(ArtType.COV, "COV", 2);
        art.OnDrive[ArtType.COV] = @"X:\ART\SLUS_203.12_COV.png";
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        cov.Delete.Execute(null);

        cov.Next.Execute(null);
        Assert.False(cov.IsMarkedForDelete);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Empty(art.Deletes);
    }

    [Fact]
    public async Task Picking_from_the_computer_undoes_the_delete()
    {
        var art = new FakeArtService();
        art.OnDrive[ArtType.COV] = @"X:\ART\SLUS_203.12_COV.png";
        var vm = await Installed(art);
        var cov = vm.Slot(ArtType.COV);
        cov.Delete.Execute(null);
        _dialogs.Images.Enqueue(@"C:\img.png");
        cov.PickLocal.Execute(null);
        Assert.False(cov.IsMarkedForDelete);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Empty(art.Deletes);
        Assert.Single(art.LocalInstalls);
    }

    [Fact]
    public async Task Delete_is_off_without_art_on_the_drive()
    {
        var vm = await Installed(new FakeArtService().WithSingle(ArtType.COV));
        Assert.False(vm.Slot(ArtType.COV).Delete.CanExecute(null));
    }

    [Fact]
    public async Task Delete_is_off_for_a_pending_game()
    {
        var art = new FakeArtService().WithSingle(ArtType.COV);
        var vm = ArtPickerViewModel.ForPending(art, _dialogs, Sample.Code, "Final Fantasy X", null, _ => { });
        await vm.LoadAsync();
        Assert.False(vm.Slot(ArtType.COV).Delete.CanExecute(null));
    }

    [Fact]
    public async Task Failed_delete_is_reported_as_a_missing_slot()
    {
        var art = new FakeArtService();
        art.OnDrive[ArtType.COV] = @"X:\ART\SLUS_203.12_COV.png";
        art.FailDelete.Add(ArtType.COV);
        var vm = await Installed(art);
        vm.Slot(ArtType.COV).Delete.Execute(null);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Contains("Frente", vm.Message);
    }

    [Fact]
    public async Task Installed_picker_uses_the_given_art_key()
    {
        var art = new FakeArtService().WithSingle(ArtType.COV);
        var vm = ArtPickerViewModel.ForInstalled(art, _dialogs, Sample.Code, "Crash", Drive, artKey: "XX.Crash.ELF");
        await vm.LoadAsync();
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(["XX.Crash.ELF"], art.InstallKeys);
    }

    [Fact]
    public async Task Shared_notice_shows_only_for_shared_codes()
    {
        var art = new FakeArtService();
        var shared = ArtPickerViewModel.ForInstalled(art, _dialogs, Sample.Code, "FFX", Drive, sharedWithOtherCopy: true);
        Assert.Equal("Este jogo tem outra cópia no pendrive. As artes valem para as duas.", shared.SharedNotice);
        var alone = await Installed(art);
        Assert.Null(alone.SharedNotice);
    }
}
