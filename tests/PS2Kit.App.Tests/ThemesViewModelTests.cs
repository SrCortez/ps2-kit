using System.IO.Compression;
using System.Text;
using System.Windows.Controls;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Themes;

namespace PS2Kit.App.Tests;

/// <summary>The "Temas" screen: the list of ThemeLab PS, the themes on the stick and what each button does.</summary>
public sealed class ThemesViewModelTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-temas-" + Guid.NewGuid().ToString("N"));
    private static readonly DriveTarget Stick = new(Root, TargetFileSystem.ExFat, 1L << 30);

    private readonly FakeDialogs _dialogs = new();
    private readonly FakeThemesBackend _backend = new();

    private static readonly CatalogTheme Own = new("Noite Neon", "SrCortez", "CC BY 4.0", "Cidade", "Um beco.", false, false, "thm_Neon",
        "thm_Neon.zip", 538_070, new string('a', 64), new Uri("https://themelabps.pages.dev/a.zip"), new Uri("https://themelabps.pages.dev/a.jpg"),
        new Uri("https://themelabps.pages.dev/tema/neon/"));
    private static readonly CatalogTheme Fan = new("PS5", "Felipe", null, "", "", true, null, null,
        "ps5.zip", 1_265_465, new string('b', 64), new Uri("https://themelabps.pages.dev/b.zip"), null, null);

    private static StickTheme On(string name, ThemeState state = ThemeState.Ready) =>
        new(name, Path.Combine(Root, "THM", "thm_" + name), 2L << 20, state);

    private async Task<ThemesViewModel> OpenAsync(DriveTarget? target)
    {
        var vm = new ThemesViewModel(_backend, _dialogs, errorDelay: _ => Task.CompletedTask);
        await vm.SetDriveAsync(target);
        await vm.OpenedAsync();
        await vm.PreviewsLoading;
        return vm;
    }

    // ---- the list of the site

    [Fact]
    public async Task Catalogue_shows_without_a_stick_split_in_two_with_the_buttons_off()
    {
        _backend.List = [Own, Fan];
        var vm = await OpenAsync(null);

        var own = Assert.Single(vm.OwnThemes);
        Assert.Equal("Por SrCortez · CC BY 4.0", own.Credit);
        Assert.Equal("Cidade · 0,5 MB", own.Details);
        Assert.Equal("Ainda não testado num PS2 de verdade.", own.Notice);
        var fan = Assert.Single(vm.FanThemes);
        Assert.Equal("Por Felipe · licença não informada", fan.Credit);
        Assert.Equal("1,2 MB", fan.Details);
        Assert.False(vm.InstallCommand.CanExecute(own));
        Assert.Equal(Strings.Reason_NoDrive, vm.InstallDisabledReason);
        Assert.Equal(Strings.Themes_StickEmptyNoDrive, vm.StickEmptyText);
    }

    [Fact]
    public void Theme_without_author_says_so() =>
        Assert.Equal("Autor não informado · licença não informada", new ThemeCard(Fan with { Author = null }).Credit);

    [Fact]
    public async Task Fan_theme_already_there_is_marked_by_its_name_even_in_a_new_session()
    {
        _backend.List = [Fan];
        _backend.OnStick.Add(On("ps5"));
        Assert.True((await OpenAsync(Stick)).FanThemes[0].IsOnStick);
    }

    [Fact]
    public async Task Refresh_keeps_the_mark_of_a_theme_whose_folder_has_another_name()
    {
        _backend.List = [Fan];   // the folder in the zip is "PS5 1080i"
        var vm = await OpenAsync(Stick);
        await vm.InstallCommand.ExecuteAsync(vm.FanThemes[0]);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.FanThemes[0].IsOnStick);
    }

    [Fact]
    public async Task Nothing_is_asked_of_the_site_before_the_tab_is_opened()
    {
        var vm = new ThemesViewModel(_backend, _dialogs);
        await vm.SetDriveAsync(Stick);
        Assert.Equal((0, 0), (_backend.ListCalls, _backend.Reads));
    }

    [Fact]
    public async Task Opening_again_asks_the_site_only_after_a_failure()
    {
        _backend.ListError = new ThemeLabException("Sem internet.");
        var vm = await OpenAsync(Stick);
        Assert.Equal("Sem internet.", vm.CatalogText);
        Assert.True(vm.IsCatalogError);
        Assert.True(vm.InstallZipCommand.CanExecute(null));   // the own file works without internet

        _backend.ListError = null;
        _backend.List = [Own];
        await vm.OpenedAsync();
        Assert.Null(vm.CatalogText);
        Assert.Single(vm.OwnThemes);
        await vm.OpenedAsync();
        Assert.Equal(2, _backend.ListCalls);
    }

    [Fact]
    public async Task Refresh_that_fails_keeps_the_list_already_shown()
    {
        _backend.List = [Own];
        var vm = await OpenAsync(Stick);
        _backend.ListError = new ThemeLabException("Sem internet.");
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Single(vm.OwnThemes);
        Assert.Equal("Sem internet.", vm.CatalogText);
    }

    [Fact]
    public async Task Empty_list_says_so()
    {
        var vm = await OpenAsync(Stick);
        Assert.Equal(Strings.Themes_CatalogEmpty, vm.CatalogText);
    }

    [Fact]
    public void Picture_that_is_not_a_picture_leaves_the_card_without_one()
    {
        Assert.Null(ThemeCard.Decode([1, 2, 3]));
        Assert.Null(ThemeCard.Decode(null));
    }

    // ---- put one of the list on the stick

    [Fact]
    public async Task Theme_of_the_list_goes_to_the_stick_and_is_marked()
    {
        _backend.List = [Own, Fan];
        var vm = await OpenAsync(Stick);
        Assert.False(vm.FanThemes[0].IsOnStick);

        await vm.InstallCommand.ExecuteAsync(vm.FanThemes[0]);

        Assert.Equal([("PS5 1080i", false)], _backend.Installs);   // the folder inside the zip gives the name
        Assert.Equal("Pus o tema PS5 1080i no pendrive. Para usar, veja no alto da tela como escolher no OPL.", vm.Status);
        Assert.False(vm.IsError);
        Assert.Equal("PS5 1080i", Assert.Single(vm.OnStick).Name);
        Assert.True(vm.FanThemes[0].IsOnStick);
        Assert.False(vm.OwnThemes[0].IsOnStick);
        Assert.True(_backend.LastPackageClosed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Theme_already_there_asks_before_changing(bool yes)
    {
        _backend.List = [Fan];
        _backend.OnStick.Add(On("PS5 1080i"));
        _dialogs.Answers.Enqueue(yes);
        var vm = await OpenAsync(Stick);
        await vm.InstallCommand.ExecuteAsync(vm.FanThemes[0]);

        Assert.Equal("O tema PS5 1080i já está no pendrive. Trocar pelo que você escolheu? O atual vai para a pasta TEMAS-GUARDADOS.", Assert.Single(_dialogs.Questions));
        Assert.Equal(yes ? [("PS5 1080i", true)] : [], _backend.Installs);
        if (!yes) Assert.Equal("Não mudei nada.", vm.Status);
    }

    [Fact]
    public async Task Download_problem_shows_its_own_text_and_writes_nothing()
    {
        _backend.List = [Own];
        _backend.DownloadError = new ThemeLabException("O arquivo não é o publicado.");
        var vm = await OpenAsync(Stick);
        await vm.InstallCommand.ExecuteAsync(vm.OwnThemes[0]);
        Assert.Equal("O arquivo não é o publicado.", vm.Status);
        Assert.True(vm.IsError);
        Assert.Empty(_backend.Installs);
        Assert.True(vm.IsIdle);
    }

    [Fact]
    public async Task Cancel_during_the_download_writes_nothing_and_is_not_an_error()
    {
        _backend.List = [Own];
        _backend.DownloadGate = new TaskCompletionSource();
        var vm = await OpenAsync(Stick);
        var run = vm.InstallCommand.ExecuteAsync(vm.OwnThemes[0]);
        Assert.True(vm.IsWriting);
        Assert.False(vm.InstallCommand.CanExecute(vm.OwnThemes[0]));
        vm.ProgressCancel!.Execute(null);
        await run;
        Assert.Equal(Strings.Apps_Cancelled, vm.Status);
        Assert.False(vm.IsError);
        Assert.False(vm.IsWriting);
        Assert.Empty(_backend.Installs);
    }

    // ---- a file or folder of the user

    [Fact]
    public async Task Own_zip_with_several_themes_asks_once_and_installs_all()
    {
        _backend.Zip = ["Azul", "Verde"];
        _dialogs.Files.Enqueue(@"C:\baixados\temas.zip");
        _dialogs.Answers.Enqueue(true);
        var vm = await OpenAsync(Stick);
        await vm.InstallZipCommand.ExecuteAsync(null);
        Assert.Equal("Achei 2 temas: Azul, Verde. Instalar todos?", Assert.Single(_dialogs.Questions));
        Assert.Equal([("Azul", false), ("Verde", false)], _backend.Installs);
        Assert.Equal("Pus 2 temas no pendrive: Azul, Verde. Para usar, veja no alto da tela como escolher no OPL.", vm.Status);
    }

    [Fact]
    public async Task No_to_several_themes_or_no_file_chosen_changes_nothing()
    {
        _backend.Zip = ["Azul", "Verde"];
        var vm = await OpenAsync(Stick);
        await vm.InstallZipCommand.ExecuteAsync(null);      // the window was closed without a file
        Assert.Null(vm.Status);
        _dialogs.Folders.Enqueue(@"C:\temas");
        await vm.InstallFolderCommand.ExecuteAsync(null);   // and No to the question
        Assert.Equal("Não mudei nada.", vm.Status);
        Assert.Empty(_backend.Installs);
    }

    [Fact]
    public async Task Failure_halfway_tells_what_was_already_put()
    {
        _backend.Zip = ["Azul", "Verde"];
        _backend.InstallErrors["Verde"] = new StickEditException("O pendrive está sem espaço.");
        _dialogs.Files.Enqueue(@"C:\temas.zip");
        _dialogs.Answers.Enqueue(true);
        var vm = await OpenAsync(Stick);
        await vm.InstallZipCommand.ExecuteAsync(null);
        Assert.Equal("O pendrive está sem espaço. Antes disso, pus no pendrive: Azul.", vm.Status);
        Assert.True(vm.IsError);
    }

    [Fact]
    public async Task Files_left_out_and_jpg_are_told()
    {
        _backend.ExtraEntries = ["leia.url", "capa.jpg"];
        _backend.Zip = ["Azul"];
        _dialogs.Files.Enqueue(@"C:\azul.zip");
        var vm = await OpenAsync(Stick);
        await vm.InstallZipCommand.ExecuteAsync(null);
        Assert.EndsWith("Deixei de fora 1 arquivo que não é de tema: leia.url. Este tema traz imagens JPG, que o OPL atual não abre; partes dele podem não aparecer.", vm.Status);
    }

    // ---- what is on the stick

    [Fact]
    public async Task Stick_list_says_each_state_and_removing_asks_first()
    {
        _backend.OnStick.AddRange([On("Azul"), On("B", ThemeState.NoConfig), On("C", ThemeState.NotListed)]);
        var vm = await OpenAsync(Stick);
        Assert.Equal([Strings.Themes_Ready, Strings.Themes_NoConfig, Strings.Themes_NotListed], vm.OnStick.Select(r => r.StateText));
        Assert.Equal("", vm.StickEmptyText);
        Assert.Equal(Strings.Reason_ChooseTheme, vm.RemoveDisabledReason);

        vm.SelectedStick = vm.OnStick[0];
        Assert.Equal("", vm.RemoveDisabledReason);
        await vm.RemoveCommand.ExecuteAsync(vm.SelectedStick);
        Assert.Equal(3, vm.OnStick.Count);   // the answer was No

        _dialogs.DangerAnswers.Enqueue(true);
        await vm.RemoveCommand.ExecuteAsync(vm.OnStick[0]);
        Assert.Equal(["B", "C"], vm.OnStick.Select(r => r.Name));
        Assert.Equal(@"Removi o tema Azul. A pasta está em TEMAS-GUARDADOS\thm_Azul 2026-12-14; pode apagar quando quiser.", vm.Status);
    }

    [Fact]
    public async Task More_themes_than_the_OPL_lists_is_told()
    {
        _backend.OnStick.AddRange(Enumerable.Range(0, 65).Select(i => On("T" + i)));
        var vm = await OpenAsync(Stick);
        Assert.Contains("no máximo 64 temas, e este pendrive tem 65", vm.LimitText);
    }

    [Fact]
    public async Task Stick_that_cannot_be_read_is_told_and_the_lock_turns_the_buttons_off()
    {
        _backend.ReadError = new StickEditException("x");
        var vm = await OpenAsync(Stick);
        Assert.Equal(Strings.Apps_ReadFailed, vm.Status);
        Assert.True(vm.IsError);
        _backend.ReadError = null;
        vm.IsLocked = true;
        Assert.Equal(Strings.Games_WaitForFormat, vm.LockNotice);
        Assert.False(vm.InstallZipCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_Busy, vm.InstallZipDisabledReason);
        vm.IsLocked = false;
        Assert.True(vm.InstallZipCommand.CanExecute(null));
    }

    // ---- the real screen

    [Fact]
    public void The_screen_shows_the_cards_and_the_stick() => Ui.Run(async () =>
    {
        _backend.List = [Own, Fan];
        _backend.OnStick.Add(On("Azul"));
        var vm = await OpenAsync(Stick);
        var view = new ThemesView { DataContext = vm };
        Ui.Host(view);
        await Ui.Settle();

        var texts = Ui.All<TextBlock>(view).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Assert.Contains("Noite Neon", texts);
        Assert.Contains("Por Felipe · licença não informada", texts);
        Assert.Equal(2, Ui.All<Button>(view).Count(b => b.IsVisible && Equals(b.Content, Strings.Themes_PutButton)));
        Assert.Single(Ui.All<DataGrid>(view).Single().Items.Cast<StickThemeRow>());
    });
}

/// <summary>Themes in memory: the packages are real (zips made here), nothing goes to a disk or to the internet.</summary>
public sealed class FakeThemesBackend : IThemesBackend
{
    public IReadOnlyList<CatalogTheme> List { get; set; } = [];
    public List<StickTheme> OnStick { get; } = [];
    public string[] Zip { get; set; } = ["PS5 1080i"];
    public string[] ExtraEntries { get; set; } = [];
    public Exception? ListError { get; set; }
    public Exception? ReadError { get; set; }
    public Exception? DownloadError { get; set; }
    public Dictionary<string, Exception> InstallErrors { get; } = [];
    public TaskCompletionSource? DownloadGate { get; set; }
    public int ListCalls { get; private set; }
    public int Reads { get; private set; }
    public List<(string Name, bool Replace)> Installs { get; } = [];

    private MemoryStream? _last;
    public bool LastPackageClosed => _last is { CanRead: false };

    private ThemePackage Package()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var name in Zip)
            {
                using (var s = zip.CreateEntry($"thm_{name}/conf_theme.cfg").Open()) s.Write(Encoding.UTF8.GetBytes("bg_color=#101010\n"));
                foreach (var extra in ExtraEntries) zip.CreateEntry($"thm_{name}/{extra}");
            }
        ms.Position = 0;
        _last = ms;
        return ThemePackage.OpenZip(ms, "tema.zip");
    }

    public Task<IReadOnlyList<CatalogTheme>> ListAsync(CancellationToken ct)
    {
        ListCalls++;
        return ListError is { } e ? Task.FromException<IReadOnlyList<CatalogTheme>>(e) : Task.FromResult(List);
    }

    public Task<byte[]?> PreviewAsync(CatalogTheme theme, CancellationToken ct) => Task.FromResult<byte[]?>(null);

    public Task<IReadOnlyList<StickTheme>> ReadAsync(string root)
    {
        Reads++;
        return ReadError is { } e ? Task.FromException<IReadOnlyList<StickTheme>>(e) : Task.FromResult<IReadOnlyList<StickTheme>>(OnStick.ToList());
    }

    public Task<ThemePackage> OpenAsync(string path) => Task.FromResult(Package());

    public async Task<ThemePackage> DownloadAsync(CatalogTheme theme, IProgress<double>? progress, CancellationToken ct)
    {
        if (DownloadGate is { } gate) await gate.Task.WaitAsync(ct);
        return DownloadError is { } e ? throw e : Package();
    }

    public Task InstallAsync(string root, ThemePackage package, ThemeCandidate theme, bool replace, IProgress<double>? progress, CancellationToken ct)
    {
        if (InstallErrors.TryGetValue(theme.Name, out var e)) return Task.FromException(e);
        Installs.Add((theme.Name, replace));
        OnStick.RemoveAll(t => t.Name == theme.Name);
        OnStick.Add(new StickTheme(theme.Name, Path.Combine(root, "THM", theme.FolderName), 1, ThemeState.Ready));
        return Task.CompletedTask;
    }

    public Task<string> RemoveAsync(string root, StickTheme theme)
    {
        OnStick.Remove(theme);
        return Task.FromResult($@"TEMAS-GUARDADOS\{Path.GetFileName(theme.Folder)} 2026-12-14");
    }
}
