using System.Windows.Controls;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Snes;

namespace PS2Kit.App.Tests;

/// <summary>The catalogue of translations in the Super Nintendo section (stage 15), over the fake backend: no internet, nothing written.</summary>
public sealed class SnesTranslationsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-snestrad-" + Guid.NewGuid().ToString("N"));
    private const uint Crc = 0x1234u;

    private readonly FakeAppsBackend _apps = new();
    private readonly FakeSnesBackend _snes = new() { Folder = @"C:\roms" };
    private readonly FakeDialogs _dialogs = new();

    private static SnesRomInfo Rom(string name, uint crc = Crc) =>
        new(Path.Combine(@"C:\roms", name), name, 512 * 1024, "JOGO", crc, false, null, null);

    private static CatalogTranslation Offer(string group = "Grupo Teste", int? progress = 100, bool download = true, string version = "1.0",
        uint crc = Crc) =>
        new("Jogo", crc, group, version, progress, new Uri("https://github.com/grupo/jogo"), "própria",
            download ? new TranslationDownload(new Uri("https://github.com/grupo/jogo.ips"), 100, new string('a', 64), "ips", TranslationCatalog.AllowedHosts) : null);

    private async Task<AppsViewModel> OpenAsync(bool withDrive = true)
    {
        _apps.Snapshot = new AppsSnapshot([], [], null);
        var vm = new AppsViewModel(_apps, _dialogs, () => false, snes: _snes);
        if (withDrive) await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.ExFat, 1L << 30));
        await vm.OpenedAsync();
        await vm.Snes!.TranslationsLoaded;
        return vm;
    }

    [Fact]
    public void A_row_with_a_translation_shows_the_group_and_the_progress() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc"), Rom("Outro.sfc", 0x9999), Rom("Sem.sfc", 0x5555)];
        _snes.Catalog = new([Offer(), Offer(group: "Só Site", crc: 0x9999, download: false)], TranslationListState.Ok);
        var snes = (await OpenAsync()).Snes!;

        Assert.True(snes.HasCatalog);
        Assert.Equal("Disponível (Grupo Teste, 100%)", snes.Roms[0].TranslationText);
        Assert.Equal("Só no site do grupo", snes.Roms[1].TranslationText);
        Assert.Equal("—", snes.Roms[2].TranslationText);
        Assert.Equal("Grupo Teste, versão 1.0, 100%", snes.Roms[0].SelectedOffer!.Text);
        Assert.Equal("Só Site, versão 1.0, 100% — só no site do grupo", snes.Roms[1].SelectedOffer!.Text);
    });

    [Fact]
    public void Translate_downloads_checks_applies_and_marks_the_row() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        var row = snes.Roms[0];
        row.Selected = false;
        snes.SelectedRom = row;
        Assert.True(snes.TranslateCommand.CanExecute(null));

        await snes.TranslateCommand.ExecuteAsync(null);

        Assert.Equal("Grupo Teste", Assert.Single(_snes.Downloads).Group);
        Assert.Equal([_snes.Downloaded.PatchPath], _snes.PatchChecks);
        Assert.Equal(_snes.Downloaded.PatchPath, row.PatchPath);
        Assert.True(row.Selected);
        Assert.EndsWith(" (traduzido)", row.Title);
        Assert.Equal("Em uso: Grupo Teste", row.TranslationText);
        Assert.Contains("com tradução", row.StateText);
        Assert.False(vm.IsError);
        Assert.Empty(_snes.Writes);   // only a choice: the stick is written by Gravar

        // It goes to the stick as the stage 14 patch file.
        await snes.WriteCommand.ExecuteAsync(null);
        Assert.Equal(_snes.Downloaded.PatchPath, Assert.Single(Assert.Single(_snes.Writes).Games).PatchPath);
    });

    [Fact]
    public void A_downloaded_patch_for_another_version_is_not_applied() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        _snes.PatchResult = new PatchCheck(false, RomPatch.OtherVersionText);
        var vm = await OpenAsync();
        vm.Snes!.SelectedRom = vm.Snes.Roms[0];

        await vm.Snes.TranslateCommand.ExecuteAsync(null);

        Assert.Null(vm.Snes.Roms[0].PatchPath);
        Assert.True(vm.IsError);
        Assert.Equal(RomPatch.OtherVersionText, vm.Status);
    });

    [Fact]
    public void A_failed_download_says_what_to_do_and_changes_nothing() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        _snes.DownloadError = new TranslationException("Confira a internet e tente de novo.");
        var vm = await OpenAsync();
        vm.Snes!.SelectedRom = vm.Snes.Roms[0];

        await vm.Snes.TranslateCommand.ExecuteAsync(null);

        Assert.Null(vm.Snes.Roms[0].PatchPath);
        Assert.True(vm.IsError);
        Assert.Equal("Confira a internet e tente de novo.", vm.Status);
        Assert.False(vm.Snes.IsDownloading);
    });

    [Fact]
    public void A_notice_opens_the_group_page_and_cannot_be_downloaded() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer(download: false)], TranslationListState.Ok);
        var snes = (await OpenAsync()).Snes!;
        snes.SelectedRom = snes.Roms[0];

        Assert.False(snes.TranslateCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_SnesOnlySite, snes.TranslateDisabledReason);
        snes.OpenSiteCommand.Execute(null);

        Assert.Equal(new Uri("https://github.com/grupo/jogo"), Assert.Single(_snes.Pages));
        Assert.Empty(_snes.Downloads);
    });

    [Fact]
    public void Without_internet_the_section_stays_with_the_file_mode() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = TranslationList.Unavailable;
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedRom = snes.Roms[0];

        Assert.False(snes.HasCatalog);
        Assert.Null(snes.TranslationNotice);
        Assert.False(vm.IsError);
        Assert.Null(vm.Status);
        Assert.False(snes.TranslateCommand.CanExecute(null));
        Assert.True(snes.PatchCommand.CanExecute(null));

        _dialogs.Files.Enqueue(@"C:\trad\certa.ips");
        snes.PatchCommand.Execute(null);
        Assert.Equal(@"C:\trad\certa.ips", snes.Roms[0].PatchPath);
    });

    [Fact]
    public void A_newer_catalogue_shows_its_notice_and_nothing_else() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([], TranslationListState.TooNew);
        var vm = await OpenAsync();
        Assert.False(vm.Snes!.HasCatalog);
        Assert.Contains("Atualize o PS2 Kit", vm.Snes.TranslationNotice);
        Assert.False(vm.IsError);
    });

    [Fact]
    public void The_credits_show_the_readme() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        var snes = (await OpenAsync()).Snes!;
        snes.SelectedRom = snes.Roms[0];

        snes.CreditsCommand.Execute(null);
        var (_, before) = Assert.Single(_dialogs.Reports);
        Assert.Contains("Grupo: Grupo Teste", before);
        Assert.Contains("Site: https://github.com/grupo/jogo", before);
        Assert.Contains(Strings.Snes_CreditsNotDownloaded, before);

        await snes.TranslateCommand.ExecuteAsync(null);
        snes.CreditsCommand.Execute(null);
        var (title, lines) = _dialogs.Reports[1];
        Assert.Equal(Strings.Snes_CreditsTitle, title);
        Assert.Contains("Versão: 1.0", lines);
        Assert.Contains("Andamento: 100%", lines);
        Assert.Contains("Tradução de teste.", lines);
        Assert.Contains("Obrigado!", lines);
    });

    [Fact]
    public void The_catalogue_is_asked_only_with_roms_and_only_once() => OneThread.Run(async () =>
    {
        _snes.Folder = null;
        _snes.Roms = [Rom("Jogo.sfc")];
        var vm = await OpenAsync();
        Assert.Equal(0, _snes.CatalogCalls);   // no folder of ROMs: nothing to look up

        _dialogs.Folders.Enqueue(@"C:\roms");
        await vm.Snes!.ChooseFolderCommand.ExecuteAsync(null);
        _dialogs.Folders.Enqueue(@"C:\roms2");
        await vm.Snes.ChooseFolderCommand.ExecuteAsync(null);
        await vm.Snes.TranslationsLoaded;

        Assert.Equal(1, _snes.CatalogCalls);
    });

    [Fact]
    public void An_empty_folder_does_not_ask_for_the_catalogue() => OneThread.Run(async () =>
    {
        _snes.Roms = [];
        await OpenAsync();
        Assert.Equal(0, _snes.CatalogCalls);
    });

    [Fact]
    public void A_catalogue_that_arrives_late_fills_the_rows_and_a_new_folder_gets_its_offers_at_once() => OneThread.Run(async () =>
    {
        var gate = new TaskCompletionSource<TranslationList>();
        _snes.CatalogGate = gate;
        _snes.Roms = [Rom("Jogo.sfc")];
        _apps.Snapshot = new AppsSnapshot([], [], null);
        var vm = new AppsViewModel(_apps, _dialogs, () => false, snes: _snes);
        await vm.OpenedAsync();
        var snes = vm.Snes!;
        Assert.Equal("—", snes.Roms[0].TranslationText);   // the list is not here yet; the section works meanwhile

        gate.SetResult(new([Offer()], TranslationListState.Ok));
        await snes.TranslationsLoaded;
        Assert.Equal("Disponível (Grupo Teste, 100%)", snes.Roms[0].TranslationText);

        _snes.Roms = [Rom("Outro.sfc")];
        _dialogs.Folders.Enqueue(@"C:\outra");
        await snes.ChooseFolderCommand.ExecuteAsync(null);
        Assert.Equal("Disponível (Grupo Teste, 100%)", snes.Roms[0].TranslationText);
    });

    [Fact]
    public void The_person_chooses_between_two_translations() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer("Parcial", 60, version: "2.0"), Offer("Completa")], TranslationListState.Ok);
        var snes = (await OpenAsync()).Snes!;
        var row = snes.Roms[0];
        snes.SelectedRom = row;

        Assert.Equal(["Completa", "Parcial"], row.Offers.Select(o => o.Translation.Group));
        Assert.Equal("Disponível (Completa, 100%) · mais 1", row.TranslationText);
        row.SelectedOffer = row.Offers[1];
        await snes.TranslateCommand.ExecuteAsync(null);

        Assert.Equal("Parcial", Assert.Single(_snes.Downloads).Group);
        Assert.Equal("Em uso: Parcial", row.TranslationText);
    });

    [Fact]
    public void Cancelling_when_the_file_had_already_arrived_still_changes_nothing() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        (_snes.DownloadGate, _snes.IgnoresCancel) = (new TaskCompletionSource(), true);
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedRom = snes.Roms[0];

        var running = snes.TranslateCommand.ExecuteAsync(null);
        snes.CancelDownloadCommand.Execute(null);
        _snes.DownloadGate.SetResult();
        await running;

        Assert.Null(snes.Roms[0].PatchPath);
        Assert.Equal(Strings.Snes_TranslationCancelled, vm.Status);
    });

    [Fact]
    public void A_download_can_be_cancelled_and_the_buttons_say_why_they_are_off() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        _snes.DownloadGate = new TaskCompletionSource();
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedRom = snes.Roms[0];

        var running = snes.TranslateCommand.ExecuteAsync(null);
        Assert.True(snes.IsDownloading);
        await Task.Yield();   // the progress comes through the queue, as in the window: let it have its turn
        Assert.Contains("50%", snes.DownloadText);
        Assert.False(snes.TranslateCommand.CanExecute(null));
        Assert.False(snes.PatchCommand.CanExecute(null));
        Assert.False(snes.WriteCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_SnesDownloading, snes.TranslateDisabledReason);
        Assert.Equal(Strings.Reason_SnesDownloading, snes.PatchDisabledReason);
        Assert.Equal(Strings.Reason_SnesDownloading, snes.WriteDisabledReason);
        Assert.True(vm.IsIdle);   // a download goes to the program's cache: the rest of the tab and the other tabs are not locked

        snes.CancelDownloadCommand.Execute(null);
        await running;

        Assert.False(snes.IsDownloading);
        Assert.Null(snes.Roms[0].PatchPath);
        Assert.Equal(Strings.Snes_TranslationCancelled, vm.Status);
        Assert.False(vm.IsError);
        Assert.True(snes.TranslateCommand.CanExecute(null));
    });

    [Fact]
    public void A_download_that_ends_after_another_folder_was_chosen_is_not_applied() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        _snes.DownloadGate = new TaskCompletionSource();
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedRom = snes.Roms[0];

        var running = snes.TranslateCommand.ExecuteAsync(null);
        _snes.Roms = [Rom("Jogo.sfc")];   // the same game in another folder: still another row
        _dialogs.Folders.Enqueue(@"C:\outra");
        await snes.ChooseFolderCommand.ExecuteAsync(null);
        _snes.DownloadGate.SetResult();
        await running;

        Assert.All(snes.Roms, r => Assert.Null(r.PatchPath));
        Assert.Equal(Strings.Snes_TranslationStale, vm.Status);
        Assert.Empty(_snes.PatchChecks);
    });

    [Fact]
    public void A_download_that_ends_after_another_stick_was_chosen_is_not_applied() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        _snes.DownloadGate = new TaskCompletionSource();
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedRom = snes.Roms[0];

        var running = snes.TranslateCommand.ExecuteAsync(null);
        await vm.SetDriveAsync(new DriveTarget(Root + "-outro", TargetFileSystem.ExFat, 1L << 30));
        _snes.DownloadGate.SetResult();
        await running;

        Assert.Null(snes.Roms[0].PatchPath);
        Assert.Equal(Strings.Snes_TranslationStale, vm.Status);
    });

    [Fact]
    public void The_same_stick_read_again_does_not_throw_the_download_away() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        _snes.DownloadGate = new TaskCompletionSource();
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedRom = snes.Roms[0];

        var running = snes.TranslateCommand.ExecuteAsync(null);
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.ExFat, 1L << 29));   // other free bytes, same stick
        _snes.DownloadGate.SetResult();
        await running;

        Assert.Equal(_snes.Downloaded.PatchPath, snes.Roms[0].PatchPath);
    });

    [Fact]
    public void A_list_box_letting_go_of_the_offer_does_not_lose_the_choice() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer("A"), Offer("B", 50)], TranslationListState.Ok);
        var row = (await OpenAsync()).Snes!.Roms[0];
        row.SelectedOffer = row.Offers[1];
        row.SelectedOffer = null;
        Assert.Same(row.Offers[1], row.SelectedOffer);
    });

    [Fact]
    public void Choosing_a_file_after_a_catalogue_translation_forgets_its_credits() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = new([Offer()], TranslationListState.Ok);
        var snes = (await OpenAsync()).Snes!;
        var row = snes.Roms[0];
        snes.SelectedRom = row;
        await snes.TranslateCommand.ExecuteAsync(null);
        Assert.NotNull(row.ChosenTranslation);

        _dialogs.Answers.Enqueue(true);
        snes.PatchCommand.Execute(null);   // the second click takes the translation off

        Assert.Null(row.PatchPath);
        Assert.Null(row.ChosenTranslation);
        Assert.Null(row.ReadMe);
        Assert.Equal("Disponível (Grupo Teste, 100%)", row.TranslationText);
    });

    [Fact]
    public void The_translation_column_and_buttons_show_only_with_a_catalogue() => Ui.Run(async () =>
    {
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.Catalog = TranslationList.Unavailable;
        var without = await OpenAsync();
        var view = new AppsView { DataContext = without };
        Ui.Host(view);
        await Ui.Settle();
        var grid = Ui.All<DataGrid>(view).Single(g => g.Name == "SnesGrid");
        Assert.Equal(System.Windows.Visibility.Collapsed, grid.Columns.Single(c => Equals(c.Header, "Tradução")).Visibility);
        Assert.DoesNotContain(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, "Traduzir"));

        var other = new FakeSnesBackend { Folder = @"C:\roms", Roms = [Rom("Jogo.sfc")], Catalog = new([Offer()], TranslationListState.Ok) };
        var with = new AppsViewModel(new FakeAppsBackend { Snapshot = new AppsSnapshot([], [], null) }, new FakeDialogs(), () => false, snes: other);
        await with.OpenedAsync();
        await with.Snes!.TranslationsLoaded;
        var shown = new AppsView { DataContext = with };
        Ui.Host(shown);
        await Ui.Settle();
        var shownGrid = Ui.All<DataGrid>(shown).Single(g => g.Name == "SnesGrid");
        Assert.Equal(System.Windows.Visibility.Visible, shownGrid.Columns.Single(c => Equals(c.Header, "Tradução")).Visibility);
        Assert.Contains(Ui.All<Button>(shown), b => b.IsVisible && Equals(b.Content, "Traduzir"));
        Assert.Contains(Ui.All<Button>(shown), b => b.IsVisible && Equals(b.Content, "Abrir site"));
        Assert.Contains(Ui.All<Button>(shown), b => b.IsVisible && Equals(b.Content, "Créditos"));
    });
}
