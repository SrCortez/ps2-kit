using System.Text.RegularExpressions;
using System.Windows.Controls;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.About;
using PS2Kit.Core.Cache;

namespace PS2Kit.App.Tests;

public sealed class AboutTests
{
    private sealed class FakeShell : IShellService
    {
        public List<string> Pages { get; } = new();
        public void OpenPage(string url) => Pages.Add(url);
        public List<string> Opened { get; } = new();
        public void OpenFolder(string path) => Opened.Add(path);
    }

    private readonly FakeClientBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeShell _shell = new();

    private SettingsViewModel Vm() => new(_backend, _dialogs, _shell);

    [Fact]
    public void About_tells_where_the_source_is_and_opens_the_two_pages()
    {
        var vm = Vm();

        // The GPL asks for the source to be offered with the program: the address is written out, not only behind a button.
        Assert.Equal("Código-fonte e avisos de erro: github.com/SrCortez/ps2-kit", vm.ProjectPageText);

        vm.OpenProjectPageCommand.Execute(null);
        vm.OpenIssuesPageCommand.Execute(null);

        Assert.Equal(["https://github.com/SrCortez/ps2-kit", "https://github.com/SrCortez/ps2-kit/issues"], _shell.Pages);
        Assert.Contains("github.com/SrCortez/ps2-kit/issues", Strings.Error_DoUnknown);
    }

    [Theory]
    [InlineData("https://github.com/SrCortez/ps2-kit", true)]
    [InlineData("http://github.com/SrCortez/ps2-kit", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("calc.exe", false)]
    [InlineData("", false)]
    public void Only_https_pages_are_handed_to_windows(string url, bool opens) =>
        Assert.Equal(opens, ShellService.IsWebPage(url));

    [Fact]
    public void About_shows_the_version_and_every_credit()
    {
        var vm = Vm();

        Assert.Equal(Strings.App_Title, vm.ProgramName);
        Assert.Equal($"Versão {AppInfo.Version}", vm.VersionText);
        Assert.Equal(Credits.Downloaded(withSuperNintendo: false).Select(c => c.What), vm.DownloadedCredits.Select(c => c.What));
        Assert.Equal(Credits.Bundled().Select(c => c.What), vm.BundledCredits.Select(c => c.What));
        Assert.All(vm.DownloadedCredits.Concat(vm.BundledCredits), c => Assert.Contains(" · ", c.Detail));
    }

    [Fact]
    public void Open_folder_buttons_open_the_data_and_log_folders()
    {
        var vm = Vm();

        vm.OpenDataFolderCommand.Execute(null);
        vm.OpenLogFolderCommand.Execute(null);

        Assert.Equal([AppPaths.DataDir, AppPaths.LogDir], _shell.Opened);
    }

    [Fact]
    public void Show_licenses_opens_the_window_with_the_embedded_text()
    {
        Vm().ShowLicensesCommand.Execute(null);

        Assert.Equal([AppInfo.LicensesText()], _dialogs.LicensesShown);
    }

    [Fact]
    public void Licenses_copy_puts_the_whole_text_on_the_clipboard()
    {
        string? copied = null;
        var vm = new LicensesViewModel("texto", t => copied = t);

        vm.CopyCommand.Execute(null);

        Assert.Equal("texto", copied);
        Assert.Equal(Strings.Licenses_Copied, vm.CopyStatus);
    }

    [Fact]
    public void Licenses_copy_with_the_clipboard_in_use_says_so_and_does_not_crash()
    {
        var vm = new LicensesViewModel("texto", _ => throw new InvalidOperationException());

        vm.CopyCommand.Execute(null);

        Assert.Equal(Strings.Licenses_CopyFailed, vm.CopyStatus);
    }

    [Fact]
    public void Credit_detail_skips_empty_parts()
    {
        var row = CreditRow.From(new CreditLine("Coisa", "Dono", "", "MIT"));

        Assert.Equal("Coisa", row.What);
        Assert.Equal("Dono · MIT", row.Detail);
    }

    [Fact]
    public void About_shows_the_trademark_and_independence_notice() => Ui.Run(async () =>
    {
        var view = new SettingsView { DataContext = Vm() };
        Ui.Host(view);
        await Ui.Settle();

        Assert.Contains("marcas da Sony Interactive Entertainment", Strings.About_Trademarks);
        Assert.Contains("projeto independente", Strings.About_Trademarks);
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == Strings.About_Trademarks);
    });

    [Theory]
    [InlineData("docs/portatil/LEIA-ME.txt")]
    [InlineData("README.md")]
    public void Package_readme_and_repository_readme_carry_the_same_trademark_notice(string file)
    {
        var text = File.ReadAllText(Path.Combine(AppInfoTests.RepoRoot(), file));

        Assert.Contains(Strings.About_Trademarks, Regex.Replace(text, @"\s+", " "));
    }

    [Fact]
    public void The_english_readme_is_ready_with_the_english_notice_but_stays_out_of_the_package_while_english_is_hidden()
    {
        var root = AppInfoTests.RepoRoot();
        var readMe = File.ReadAllText(Path.Combine(root, "docs", "portatil", "READ-ME.txt"));
        var en = Strings.ResourceManager.GetString(nameof(Strings.About_Trademarks), System.Globalization.CultureInfo.GetCultureInfo("en"))!;

        Assert.Contains(en, Regex.Replace(readMe, @"\s+", " "));
        // When PendingFeatures.English is turned on in the Release build, READ-ME.txt joins LEIA-ME.txt in scripts/publicar.ps1
        // (see the internal notes on the English review) and this line turns into Assert.Contains.
        Assert.DoesNotContain("READ-ME.txt", File.ReadAllText(Path.Combine(root, "scripts", "publicar.ps1")));
    }

    [Fact]
    public void The_language_button_shows_only_when_english_is_shown()
    {
        Assert.False(Vm().CanSwitchLanguage);
        Assert.True(new SettingsViewModel(_backend, _dialogs, _shell, canSwitchLanguage: true).CanSwitchLanguage);
    }

    [Fact]
    public void Switching_saves_the_other_language_keeps_the_rest_and_says_to_reopen()
    {
        _backend.Settings = new PS2Kit.Core.Settings.AppSettings(@"D:\Jogos") { NewestApps = true };
        var vm = new SettingsViewModel(_backend, _dialogs, _shell, canSwitchLanguage: true);

        vm.SwitchLanguageCommand.Execute(null);

        Assert.Equal(Language.English, _backend.Settings.Language);   // the tests run in Portuguese
        Assert.Equal(@"D:\Jogos", _backend.Settings.LibraryFolder);
        Assert.True(_backend.Settings.NewestApps);
        Assert.Equal(Strings.About_SwitchDone, vm.LanguageNote);
        Assert.Equal(Language.Portuguese, Language.Current);   // it changes only at the next start
    }

    [Fact]
    public void A_second_click_goes_back_to_the_language_of_now_and_the_button_says_so()
    {
        var vm = new SettingsViewModel(_backend, _dialogs, _shell, canSwitchLanguage: true);
        Assert.Equal(Strings.About_SwitchLanguage, vm.SwitchLanguageText);

        vm.SwitchLanguageCommand.Execute(null);
        Assert.Equal(Strings.About_SwitchBack, vm.SwitchLanguageText);

        vm.SwitchLanguageCommand.Execute(null);

        Assert.Equal(Language.Portuguese, _backend.Settings.Language);
        Assert.Equal(Strings.About_SwitchUndone, vm.LanguageNote);
        Assert.Equal(Strings.About_SwitchLanguage, vm.SwitchLanguageText);

        vm.SwitchLanguageCommand.Execute(null);   // and once more: English again
        Assert.Equal(Language.English, _backend.Settings.Language);
        Assert.Equal(Strings.About_SwitchDone, vm.LanguageNote);
    }

    [Fact]
    public void A_switch_that_cannot_be_saved_says_what_to_do()
    {
        _backend.SaveFails = new UnauthorizedAccessException();
        var vm = new SettingsViewModel(_backend, _dialogs, _shell, canSwitchLanguage: true);

        vm.SwitchLanguageCommand.Execute(null);

        Assert.Equal(Strings.About_SwitchFailed, vm.LanguageNote);
    }

    [Fact]
    public void The_about_section_has_the_language_button_bound_to_its_switch()
    {
        var xaml = File.ReadAllText(Path.Combine(LayoutTests.AppSource(), "Views", "SettingsView.xaml"));

        Assert.Contains("SwitchLanguageText", xaml);
        Assert.Contains("SwitchLanguageCommand", xaml);
        Assert.Contains("CanSwitchLanguage", xaml);
        Assert.Contains("LanguageNote", xaml);
    }
}
