using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Settings;
using PS2Kit.Core.Sharing;

namespace PS2Kit.App.Tests;

/// <summary>The card "Biblioteca de rede" of the settings, with a pretend PC (no disk is touched).</summary>
public sealed class SettingsNetworkTests
{
    private readonly FakeClientBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly Shell _shell = new();
    private static readonly NetworkFolder Saved = new(@"D:\PS2Rede", @"\\?\Volume{1}\");

    private sealed class Shell : IShellService
    {
        public List<string> Pages { get; } = [];
        public void OpenPage(string url) => Pages.Add(url);
        public void OpenFolder(string path) { }
    }

    /// <summary>Every folder of D: is an internal NTFS folder that exists and is empty.</summary>
    private sealed class Facts : IFolderFacts
    {
        public DriveType TypeOf(string root) => root.StartsWith('D') ? DriveType.Fixed : DriveType.Removable;
        public string? PhysicalVolumeOf(string folder) => @"\\?\Volume{1}\";
        public string? RealPathOf(string folder) => folder;
        public bool IsLink(string path) => false;
        public DiskPlace PlaceOf(string folder) => DiskPlace.Internal;
        public bool Exists(string folder) => true;
        public IReadOnlyList<string> Entries(string folder) => [];
        public bool IsReadOnly(string folder) => false;
        public InsideProblem? ProblemInside(string folder) => null;
    }

    private static readonly NetworkChoice Shown = new(new NetworkLibrary(new Facts()), () => new([], [], [@"D:\Acervo PS2"]));

    private static Task InPlace(Action work)
    {
        work();
        return Task.CompletedTask;
    }

    private SettingsViewModel Screen(NetworkChoice? network) => new(_backend, _dialogs, _shell, offScreen: InPlace, network: network);

    [Fact]
    public void Hidden_the_card_is_not_shown_and_a_saved_library_is_kept_untouched()
    {
        _backend.Settings = new AppSettings(@"D:\Acervo PS2") { NetworkFolder = Saved };
        var vm = Screen(null);

        Assert.False(vm.ShowsNetwork);
        Assert.Null(vm.NetworkFolder);
        vm.ClearNetworkFolderCommand.Execute(null);
        vm.ChooseNetworkFolderCommand.Execute(null);
        // Other settings are saved with "with": the saved library goes along, never lost.
        vm.NewestApps = true;
        Assert.Equal(Saved, _backend.Settings.NetworkFolder);
        Assert.All(_backend.Saved, s => Assert.Equal(Saved, s.NetworkFolder));
        Assert.Empty(_dialogs.DangerQuestions);
    }

    // Changed in the correction round of stage 12: before, with the function hidden, a games folder inside a saved
    // library was accepted. Now it is refused always (an old settings file may keep one), without naming the library.
    [Fact]
    public void Hidden_a_games_folder_inside_a_saved_library_is_refused_without_naming_it()
    {
        _backend.Settings = new AppSettings(null) { NetworkFolder = Saved };
        var vm = Screen(null);
        _dialogs.Folders.Enqueue(@"D:\PS2Rede\Jogos");
        vm.ChooseLibraryCommand.Execute(null);
        Assert.Null(_backend.Settings.LibraryFolder);
        Assert.Equal(Strings.Net_FolderInUse, vm.OrganizeMessage);
        Assert.DoesNotContain("rede", vm.OrganizeMessage, StringComparison.OrdinalIgnoreCase);
        _dialogs.Folders.Enqueue(@"D:\PS2Rede\Jogos");
        vm.ChoosePs1Command.Execute(null);
        Assert.Null(_backend.Settings.Ps1Folder);
        Assert.Equal(Strings.Net_FolderInUse, vm.Ps1Message);

        _dialogs.Folders.Enqueue(@"D:\Acervo PS2");
        vm.ChooseLibraryCommand.Execute(null);
        Assert.Equal(@"D:\Acervo PS2", _backend.Settings.LibraryFolder);
    }

    [Fact]
    public void A_games_folder_that_reaches_the_library_by_another_spelling_is_refused()
    {
        _backend.Settings = new AppSettings(null) { NetworkFolder = Saved };
        // X:\ is another letter (SUBST) of D:\PS2Rede: compared by real place, X:\Jogos is inside the library.
        var vm = new SettingsViewModel(_backend, _dialogs, _shell, offScreen: InPlace, network: null,
            nests: (a, b) => (a.StartsWith(@"X:\", StringComparison.OrdinalIgnoreCase) ? @"D:\PS2Rede" + a[2..] : a)
                .StartsWith(b, StringComparison.OrdinalIgnoreCase));
        _dialogs.Folders.Enqueue(@"X:\Jogos");
        vm.ChooseLibraryCommand.Execute(null);
        Assert.Null(_backend.Settings.LibraryFolder);
        Assert.Equal(Strings.Net_FolderInUse, vm.OrganizeMessage);
    }

    [Fact]
    public async Task Shown_a_good_folder_is_kept_only_after_the_yes()
    {
        var vm = Screen(Shown);
        Assert.True(vm.ShowsNetwork);
        Assert.Null(vm.NetworkFolder);

        _dialogs.Folders.Enqueue(@"D:\PS2Rede");
        _dialogs.DangerAnswers.Enqueue(false);
        await vm.ChooseNetworkFolderCommand.ExecuteAsync(null);
        Assert.Null(_backend.Settings.NetworkFolder);
        Assert.Equal(Strings.Net_ConfirmYes, Assert.Single(_dialogs.DangerConfirmTexts));
        Assert.Contains(@"D:\PS2Rede", _dialogs.DangerQuestions[0]);

        _dialogs.Folders.Enqueue(@"D:\PS2Rede");
        _dialogs.DangerAnswers.Enqueue(true);
        await vm.ChooseNetworkFolderCommand.ExecuteAsync(null);
        Assert.Equal(@"D:\PS2Rede", _backend.Settings.NetworkFolder?.Path);
        Assert.Equal(@"D:\PS2Rede", vm.NetworkFolder);
    }

    [Fact]
    public async Task Shown_a_refused_folder_says_why_and_asks_nothing()
    {
        var vm = Screen(Shown);
        _dialogs.Folders.Enqueue(@"D:\Acervo PS2\Rede");
        await vm.ChooseNetworkFolderCommand.ExecuteAsync(null);
        Assert.Equal(NetworkLibrary.GamesText, vm.NetworkMessage);
        _dialogs.Folders.Enqueue(@"E:\Rede");
        await vm.ChooseNetworkFolderCommand.ExecuteAsync(null);
        Assert.Equal(NetworkLibrary.ExternalText, vm.NetworkMessage);
        Assert.Empty(_dialogs.DangerQuestions);
        Assert.Null(_backend.Settings.NetworkFolder);
    }

    [Fact]
    public void Stop_forgets_the_folder_and_keeps_its_files()
    {
        _backend.Settings = new AppSettings(null) { NetworkFolder = Saved };
        var vm = Screen(Shown);
        var changed = 0;
        vm.NetworkFolderChanged += () => changed++;
        vm.ClearNetworkFolderCommand.Execute(null);
        Assert.Null(_backend.Settings.NetworkFolder);
        Assert.Equal(Strings.Net_Stopped, vm.NetworkMessage);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Shown_a_games_folder_that_nests_with_the_library_is_refused_either_way()
    {
        _backend.Settings = new AppSettings(@"D:\Acervo PS2") { NetworkFolder = Saved };
        var vm = Screen(Shown);
        foreach (var folder in new[] { @"D:\", @"D:\PS2Rede", @"d:\ps2rede\DVD" })
        {
            _dialogs.Folders.Enqueue(folder);
            vm.ChooseLibraryCommand.Execute(null);
            Assert.Equal(@"D:\Acervo PS2", _backend.Settings.LibraryFolder);
            Assert.Equal(Strings.Net_GamesFolderInside, vm.OrganizeMessage);
            _dialogs.Folders.Enqueue(folder);
            vm.ChoosePs1Command.Execute(null);
            Assert.Null(_backend.Settings.Ps1Folder);
            Assert.Equal(Strings.Net_GamesFolderInside, vm.Ps1Message);
        }
        _dialogs.Folders.Enqueue(@"D:\Jogos PS1");
        vm.ChoosePs1Command.Execute(null);
        Assert.Equal(@"D:\Jogos PS1", _backend.Settings.Ps1Folder);
        Assert.Null(vm.Ps1Message);
    }

    // Rule 7: renaming the original in the games folder does not rename its second name; the report says so.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Organizing_the_games_folder_says_the_library_keeps_the_old_names(bool shown, bool told)
    {
        _backend.Settings = new AppSettings(@"X:\Acervo") { NetworkFolder = Saved };
        var rename = new PS2Kit.Core.Library.LibraryRename(@"X:\Acervo\a.iso", @"X:\Acervo\SLUS_1.A.iso", "", "Código na frente");
        _backend.LibraryPlan = new PS2Kit.Core.Library.LibraryNamePlan([rename], []);
        _backend.RenameReport = new PS2Kit.Core.Library.LibraryRenameReport([new(rename.FromPath, rename.ToPath)], []);
        _dialogs.OnLibraryNames = _ => true;
        var vm = Screen(shown ? Shown : null);

        await vm.OrganizeLibraryCommand.ExecuteAsync(null);

        var report = Assert.Single(_dialogs.Reports);
        Assert.Equal(told, report.Lines.Contains(Strings.Net_OrganizeNote));
    }

    [Fact]
    public void Help_opens_the_page_of_the_function()
    {
        Screen(Shown).OpenNetworkHelpCommand.Execute(null);
        Assert.EndsWith("/docs/ajuda/jogar-pela-rede.md", Assert.Single(_shell.Pages));
    }
}
