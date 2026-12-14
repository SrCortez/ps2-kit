using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.Tests;

public sealed class DriveViewModelTests
{
    private const long Gib = 1024L * 1024 * 1024;
    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeGamesBackend _backend = new();

    private readonly FakeClientBackend _client = new();

    private MainViewModel Main() =>
        new(new DriveViewModel(_drives, _dialogs), new GamesViewModel(_backend, new FakeArtService(), _drives, _dialogs),
            FakeFormat.Screen(_dialogs), new ClientViewModel(_client, new FakeArtService(), _dialogs), new SettingsViewModel(_client, _dialogs), Ui.Apps(), Ui.Themes());

    [Fact]
    public void Describes_drives_in_brazilian_format()
    {
        var d = new DriveChoice(@"G:\", "SANDISK", "exFAT", (long)(41.2 * Gib), (long)(58.6 * Gib), IsFolder: false);
        Assert.Equal(@"G:\ SANDISK", d.Name);
        Assert.Equal("exFAT · 41,2 GB livres de 58,6 GB", d.Details);
        Assert.Equal(@"G:\ (sem nome)", (d with { Label = "" }).Name);
    }

    [Fact]
    public async Task Selecting_a_fat32_drive_sets_games_target_and_old_opl()
    {
        _drives.Drives.Add(new DriveChoice(@"G:\", "PS2", "FAT32", 10 * Gib, 16 * Gib, false));
        _drives.Targets[@"G:\"] = new DriveTarget(@"G:\", TargetFileSystem.Fat32, 10 * Gib);
        var main = Main();
        await main.Drive.Refresh.ExecuteAsync(null);
        Assert.Single(main.Drive.Drives);

        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        Assert.Equal(@"G:\", main.Games.Target?.Root);
        Assert.True(main.Games.OldOpl);
        Assert.Contains(@"G:\", main.CurrentDriveText);
    }

    [Fact]
    public async Task Folder_can_be_used_as_a_test_drive()
    {
        _drives.Targets[@"D:\Teste PS2Kit"] = new DriveTarget(@"D:\Teste PS2Kit", TargetFileSystem.Ntfs, 100 * Gib);
        _dialogs.Folders.Enqueue(@"D:\Teste PS2Kit");
        var main = Main();

        await main.Drive.UseFolderCommand.ExecuteAsync(null);

        Assert.Equal(@"D:\Teste PS2Kit", main.Games.Target?.Root);
        Assert.True(main.Drive.Selected?.IsFolder);
        Assert.False(main.Games.OldOpl);
    }

    [Fact]
    public async Task Drive_that_vanished_shows_message_and_clears_target()
    {
        _drives.Drives.Add(new DriveChoice(@"G:\", "PS2", "FAT32", 10 * Gib, 16 * Gib, false));
        var main = Main();
        await main.Drive.Refresh.ExecuteAsync(null);

        await main.Drive.SelectAsync(main.Drive.Drives[0]);

        Assert.Null(main.Games.Target);
        // The text of the exception (Windows', in the language of the PC) never reaches the screen.
        Assert.Equal(Strings.Drive_ApplyFailed, main.Drive.Message);
    }

    [Fact]
    public async Task Drive_box_shows_the_free_space_left_after_games_are_written()
    {
        // Achado no teste em pendrive real de 06/12/2026: depois de gravar, o topo dizia 2,4 GB livres e a caixa
        // do pendrive continuava com os 3,3 GB da primeira leitura.
        _drives.Drives.Add(new DriveChoice(@"G:\", "PS2", "exFAT", (long)(3.3 * Gib), (long)(7.4 * Gib), false));
        _drives.Targets[@"G:\"] = new DriveTarget(@"G:\", TargetFileSystem.ExFat, (long)(3.3 * Gib));
        var main = Main();
        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        var targetChanges = 0;
        var notify = main.Drive.TargetChanged!;
        main.Drive.TargetChanged = t => { targetChanges++; return notify(t); };

        _drives.Targets[@"G:\"] = new DriveTarget(@"G:\", TargetFileSystem.ExFat, (long)(2.4 * Gib));
        await main.Games.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("exFAT · 2,4 GB livres de 7,4 GB", main.Drive.Selected?.Details);
        Assert.Equal("exFAT · 2,4 GB livres de 7,4 GB", main.Drive.Drives.Single().Details);
        Assert.Contains("2,4 GB", main.CurrentDriveText);
        Assert.Equal(0, targetChanges); // only the text changes: the stick is not read again
    }

    [Fact]
    public async Task No_removable_drive_explains_what_to_do()
    {
        var main = Main();
        await main.Drive.Refresh.ExecuteAsync(null);
        Assert.Contains("Conecte", main.Drive.Message);
    }

    [Fact]
    public void Navigation_starts_on_client_screen_and_switches()
    {
        var main = Main();
        Assert.Same(main.Client, main.CurrentPage);
        main.ShowGames.Execute(null);
        Assert.Same(main.Games, main.CurrentPage);
    }
}
