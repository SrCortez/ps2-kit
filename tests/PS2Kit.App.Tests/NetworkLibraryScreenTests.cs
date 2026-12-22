using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Settings;
using PS2Kit.Core.Sharing;

namespace PS2Kit.App.Tests;

/// <summary>The drive box and the "Jogos" screen with the network library (stage 12). Only fakes: no disk is touched.</summary>
public sealed class NetworkLibraryScreenTests
{
    private const long Gib = 1024L * 1024 * 1024;
    private const string Stick = @"E:\";
    private const string Library = @"D:\PS2Rede";

    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeGamesBackend _backend = new();

    private static readonly DriveChoice LibraryItem = new(Library, "", "NTFS", 0, 0, IsFolder: false) { IsNetworkLibrary = true };

    public NetworkLibraryScreenTests()
    {
        _drives.Drives.Add(new DriveChoice(Stick, "PS2", "exFAT", 10 * Gib, 32 * Gib, false));
        _drives.Targets[Stick] = new DriveTarget(Stick, TargetFileSystem.Fat32, 10 * Gib);
        // A full disk: a second name takes no space, so the list to add must not complain.
        _drives.Targets[Library] = new DriveTarget(Library, TargetFileSystem.Ntfs, 0);
        _drives.WithUlCfg.Add(Library);
    }

    private static bool IsLibrary(string root) => string.Equals(root.TrimEnd('\\'), Library, StringComparison.OrdinalIgnoreCase);

    private GamesViewModel Games() =>
        new(_backend, new FakeArtService(), _drives, _dialogs) { IsNetworkLibraryRoot = IsLibrary };

    private async Task<GamesViewModel> InLibrary(params InstalledGame[] games)
    {
        _backend.OnDrive.AddRange(games);
        var vm = Games();
        await vm.SetDriveAsync(_drives.Targets[Library]);
        return vm;
    }

    private static InstalledGame Game(string title, GameStorage storage = GameStorage.IsoDvd, string? ext = ".iso") =>
        new(new GameCode("SLUS_203.12"), title, storage, Path.Combine(Library, "DVD", title + ext), Gib, []);

    [Fact]
    public async Task The_library_is_the_last_item_of_the_drive_box_and_is_never_chosen_by_itself()
    {
        var drive = new DriveViewModel(_drives, _dialogs) { NetworkItem = () => LibraryItem };
        await drive.RefreshAsync();
        Assert.Equal([Stick, Library], drive.Drives.Select(d => d.Root));
        Assert.Null(drive.Selected);
        Assert.Equal(string.Format(Format.Culture, Strings.Net_DriveItem, Library), drive.Drives[1].Name);
        Assert.Null(drive.Message);

        _drives.Drives.Clear();
        await drive.RefreshAsync();
        Assert.Equal(Strings.Drive_NoneFound, drive.Message);   // the library alone is no pendrive
        Assert.Null(drive.Selected);
    }

    [Fact]
    public async Task Hidden_the_drive_box_has_no_library()
    {
        var drive = new DriveViewModel(_drives, _dialogs);
        await drive.RefreshAsync();
        Assert.Equal([Stick], drive.Drives.Select(d => d.Root));
    }

    [Fact]
    public async Task In_the_library_the_banner_shows_and_old_opl_and_zso_stay_off_with_the_reason()
    {
        var vm = await InLibrary(Game("A"));
        Assert.True(vm.IsNetworkLibrary);
        Assert.Equal(Strings.Net_Banner, vm.NetworkBanner);
        Assert.False(vm.OldOpl); // even with an ul.cfg in it

        vm.OldOpl = true;
        Assert.False(vm.OldOpl);
        Assert.Equal(Strings.Net_NoSplit, vm.StatusMessage);
        vm.Zso = true;
        Assert.False(vm.Zso);
        Assert.Equal(Strings.Net_NoConvert, vm.StatusMessage);

        await vm.SetDriveAsync(_drives.Targets[Stick]);
        Assert.False(vm.IsNetworkLibrary);
        Assert.Equal("", vm.NetworkBanner);
        Assert.True(vm.OldOpl);
    }

    [Fact]
    public async Task On_a_pendrive_nothing_changes_even_with_the_check_set()
    {
        var vm = Games();
        await vm.SetDriveAsync(_drives.Targets[Stick]);
        vm.Selected = null;
        Assert.True(vm.ReadFromDiscCommand.CanExecute(null));
        Assert.Equal("", vm.ReadFromDiscDisabledReason);
        vm.Zso = true;
        Assert.True(vm.Zso);
    }

    [Fact]
    public async Task Closed_functions_are_off_and_say_why()
    {
        var vm = await InLibrary(Game("A"), Game("B", GameStorage.Ul, ext: null), Game("C", ext: ".zso"));
        Assert.False(vm.ReadFromDiscCommand.CanExecute(null));
        Assert.Equal(Strings.Net_NoOtherSource, vm.ReadFromDiscDisabledReason);
        Assert.False(vm.ConvertManyCommand.CanExecute(null));
        Assert.Equal(Strings.Net_NoConvert, vm.ConvertManyDisabledReason);

        vm.Selected = vm.Shown.Single(g => g.Title == "A");
        Assert.False(vm.ConvertCommand.CanExecute(null));
        Assert.Equal(Strings.Net_NoConvert, vm.ConvertDisabledReason);
        Assert.True(vm.RenameCommand.CanExecute(null));
        Assert.True(vm.DeleteCommand.CanExecute(null));

        vm.Selected = vm.Shown.Single(g => g.Title == "B");
        Assert.False(vm.RenameCommand.CanExecute(null));
        Assert.False(vm.DeleteCommand.CanExecute(null));
        Assert.Equal(Strings.Net_UlOnlyListed, vm.RenameDisabledReason);
        Assert.Equal(Strings.Net_UlOnlyListed, vm.DeleteDisabledReason);
    }

    [Fact]
    public async Task Adding_judges_no_free_space_and_asks_once_before_copying()
    {
        _backend.ToPrepare.Add(Sample.Pending("Um"));
        _backend.ToPrepare.Add(Sample.Pending("Dois", code: "SLUS_209.46"));
        var vm = await InLibrary();
        await vm.AddPathsAsync([@"C:\teste\um.iso"]);
        Assert.All(vm.Pending, p => Assert.True(p.CanAdd));

        _backend.MustCopy = _ => true;
        _dialogs.Answers.Enqueue(false);
        await vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.Empty(_backend.Added);
        Assert.Equal(Strings.Net_CopyDeclined, vm.StatusMessage);
        Assert.Equal([Strings.Net_CopyQuestion], _dialogs.Questions);

        _dialogs.Answers.Enqueue(true);
        await vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.Equal(2, _backend.Added.Count);
        Assert.Equal([true, true], _backend.CopyAllowed);
        Assert.Equal(2, _dialogs.Questions.Count); // once per click, not once per game
    }

    [Fact]
    public async Task Adding_by_second_name_asks_nothing()
    {
        _backend.ToPrepare.Add(Sample.Pending("Um"));
        var vm = await InLibrary();
        await vm.AddPathsAsync([@"C:\teste\um.iso"]);
        await vm.AddToDriveCommand.ExecuteAsync(null);
        Assert.Single(_backend.Added);
        Assert.Equal([false], _backend.CopyAllowed);
        Assert.Empty(_dialogs.Questions);
    }

    // Changed in the correction round: with the original in the games folder the game file is no longer listed under
    // "Vai para a Lixeira"; it leaves only the network. A state that could not be read (null) goes to the Recycle Bin.
    [Theory]
    [InlineData(LinkState.OriginalElsewhere, nameof(Strings.Net_OriginalMoved))]
    [InlineData(LinkState.OnlyCopy, nameof(Strings.Net_OriginalGone))]
    [InlineData(LinkState.Unknown, nameof(Strings.Net_OriginalUnknown))]
    [InlineData(null, nameof(Strings.Net_OriginalUnknown))]
    public async Task The_delete_question_says_recycle_bin_and_why(LinkState? state, string line)
    {
        _backend.LinkState = state;
        var vm = await InLibrary(Game("A"));
        vm.Selected = vm.Shown.Single();
        _dialogs.DangerAnswers.Enqueue(false);
        await vm.DeleteCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.DangerQuestions);
        Assert.Contains(Strings.Net_DeleteHeader, question);
        Assert.DoesNotContain(Strings.Delete_WhatGoes, question);
        Assert.DoesNotContain(Strings.Net_OriginalStays, question);
        Assert.Contains(Strings.ResourceManager.GetString(line, Strings.Culture)!, question);
        Assert.Equal(Strings.Net_DeleteConfirm, Assert.Single(_dialogs.DangerConfirmTexts));
        Assert.Empty(_backend.Deletes);
    }

    [Fact]
    public async Task The_delete_question_says_the_game_leaves_only_the_network_when_the_original_stays()
    {
        _backend.LinkState = LinkState.OriginalInGamesFolder;
        var vm = await InLibrary(Game("A"));
        vm.Selected = vm.Shown.Single();
        _dialogs.DangerAnswers.Enqueue(false);
        await vm.DeleteCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.DangerQuestions);
        var lines = question.Split('\n');
        var header = Array.IndexOf(lines, Strings.Net_OriginalStays);
        Assert.True(header >= 0, question);
        Assert.EndsWith("A.iso", lines[header + 1]);
        Assert.DoesNotContain(Strings.Net_DeleteHeader, question);
        Assert.DoesNotContain(Strings.Net_OriginalGone, question);
        Assert.DoesNotContain(Strings.Net_OriginalUnknown, question);
        Assert.Equal(Strings.Net_DeleteConfirm, Assert.Single(_dialogs.DangerConfirmTexts));
        Assert.Empty(_backend.Deletes);
    }

    [Fact]
    public async Task The_delete_question_of_a_pendrive_is_as_before()
    {
        _backend.LinkState = LinkState.OnlyCopy; // never asked on a pendrive
        _backend.OnDrive.Add(Game("A") with { Path = Path.Combine(Stick, "DVD", "A.iso") });
        var vm = Games();
        await vm.SetDriveAsync(_drives.Targets[Stick]);
        vm.Selected = vm.Shown.Single();
        await vm.DeleteCommand.ExecuteAsync(null);
        var question = Assert.Single(_dialogs.DangerQuestions);
        Assert.Contains(Strings.Delete_WhatGoes, question);
        Assert.DoesNotContain(Strings.Net_OriginalGone, question);
        Assert.Equal(Strings.Delete_Confirm, Assert.Single(_dialogs.DangerConfirmTexts));
    }

    [Fact]
    public async Task The_other_screens_see_no_drive_while_the_library_is_chosen()
    {
        var client = new FakeClientBackend { Settings = new AppSettings(null) };
        var drive = new DriveViewModel(_drives, _dialogs) { NetworkItem = () => LibraryItem };
        var main = new MainViewModel(drive, Games(), FakeFormat.Screen(_dialogs),
            new ClientViewModel(client, new FakeArtService(), _dialogs), new SettingsViewModel(client, _dialogs, offScreen: w => { w(); return Task.CompletedTask; }),
            new AppsViewModel(new FakeAppsBackend(), _dialogs, () => false), new ThemesViewModel(new FakeThemesBackend(), _dialogs));
        await drive.RefreshAsync();

        await drive.SelectAsync(drive.Drives.Single(d => d.IsNetworkLibrary));
        Assert.True(main.Games.IsNetworkLibrary);
        Assert.Null(main.Client.Target);
        Assert.False(main.Apps.HasDrive);
        Assert.False(main.Themes.HasDrive);

        await drive.SelectAsync(drive.Drives.Single(d => !d.IsNetworkLibrary));
        Assert.NotNull(main.Client.Target);
        Assert.True(main.Apps.HasDrive);
    }
}
