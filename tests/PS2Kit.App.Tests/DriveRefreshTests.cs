using System.Windows.Controls;
using System.Windows.Data;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.Tests;

/// <summary>
/// "Atualizar lista" must not erase the games to add nor the "OPL antigo" choice, even though the drive ListBox
/// pushes SelectedItem = null while its items are being replaced.
/// </summary>
public sealed class DriveRefreshTests
{
    private const long Gib = 1024L * 1024 * 1024;
    // Never created: the Core rules only probe it, so no real drive is touched.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-refresh-" + Guid.NewGuid().ToString("N"));

    private readonly FakeDriveService _drives = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeGamesBackend _backend = new();

    private MainViewModel Main()
    {
        _drives.Drives.Add(new DriveChoice(Root, "PS2", "FAT32", 10 * Gib, 16 * Gib, false));
        _drives.Targets[Root] = new DriveTarget(Root, TargetFileSystem.Fat32, 10 * Gib);
        _backend.ToPrepare.Add(Sample.Pending());
        var client = new FakeClientBackend();
        return new MainViewModel(new DriveViewModel(_drives, _dialogs),
            new GamesViewModel(_backend, new FakeArtService(), _drives, _dialogs), FakeFormat.Screen(_dialogs),
            new ClientViewModel(client, new FakeArtService(), _dialogs), new SettingsViewModel(client, _dialogs), Ui.Apps(), Ui.Themes());
    }

    private async Task PrepareAsync(MainViewModel main)
    {
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        await main.Games.AddPathsAsync([@"C:\isos"]);
        main.Games.OldOpl = false; // the user's choice (FAT32 turned it on by default)
        // Next refresh reports a different free space, so the list item is a new record.
        _drives.Drives[0] = _drives.Drives[0] with { FreeBytes = 9 * Gib };
        _drives.Targets[Root] = new DriveTarget(Root, TargetFileSystem.Fat32, 9 * Gib);
    }

    private static void AssertKept(MainViewModel main)
    {
        Assert.Single(main.Games.Pending);
        Assert.False(main.Games.OldOpl);
        Assert.Equal(Root, main.Games.Target?.Root);
        Assert.Equal(9 * Gib, main.Games.Target?.FreeBytes);
        Assert.Equal(Root, main.Drive.Selected?.Root);
    }

    [Fact]
    public async Task Refresh_keeps_pending_and_old_opl_when_list_pushes_null_selection()
    {
        var main = Main();
        await main.Drive.Refresh.ExecuteAsync(null);
        await PrepareAsync(main);

        // What a bound ListBox does: an item that leaves the list stops being selected.
        main.Drive.Drives.CollectionChanged += (_, e) =>
        {
            if (main.Drive.Selected is { } s && !main.Drive.Drives.Contains(s)) main.Drive.Selected = null;
        };
        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Selected);

        AssertKept(main);
    }

    [Fact]
    public void Refresh_keeps_pending_and_old_opl_with_a_real_bound_listbox() => Ui.Run(async () =>
    {
        var main = Main();
        var list = Bound(main);

        await main.Drive.Refresh.ExecuteAsync(null);
        await PrepareAsync(main);
        Assert.Same(main.Drive.Selected, list.SelectedItem);

        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Selected);

        AssertKept(main);
        Assert.Equal(main.Drive.Selected, list.SelectedItem);
    });

    [Fact]
    public async Task Drive_that_vanished_on_refresh_clears_the_target()
    {
        var main = Main();
        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        _drives.Drives.Clear();

        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Selected);

        Assert.Null(main.Drive.Selected);
        Assert.Null(main.Games.Target);
    }

    [Fact]
    public void Drive_that_vanished_on_refresh_clears_the_target_with_a_real_bound_listbox() => Ui.Run(async () =>
    {
        var main = Main();
        var list = Bound(main);
        await main.Drive.Refresh.ExecuteAsync(null);
        await PrepareAsync(main);
        Assert.NotNull(main.Games.Target);
        _drives.Drives.Clear();

        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Selected);

        Assert.Null(main.Drive.Selected);
        Assert.Null(list.SelectedItem);
        Assert.Null(main.Games.Target);
        Assert.Empty(main.Games.Pending);
        Assert.False(main.Games.AddToDriveCommand.CanExecute(null));
    });

    [Fact]
    public async Task Failure_while_applying_a_drive_is_shown_not_lost()
    {
        var drive = new DriveViewModel(_drives, _dialogs);
        _drives.Drives.Add(new DriveChoice(Root, "PS2", "FAT32", 10 * Gib, 16 * Gib, false));
        _drives.Targets[Root] = new DriveTarget(Root, TargetFileSystem.Fat32, 10 * Gib);
        drive.TargetChanged = _ => throw new InvalidOperationException("falhou");
        await drive.Refresh.ExecuteAsync(null);

        await drive.SelectAsync(drive.Drives[0]); // must not throw

        Assert.DoesNotContain("falhou", drive.Message);
        // Not an expected failure: it also reaches the error window and the record.
        var shown = Assert.Single(_dialogs.Errors);
        Assert.Contains("falhou", shown.Details);
        Assert.Contains("Atualizar", drive.Message);
    }

    /// <summary>A ListBox bound like DriveView.xaml: ItemsSource and SelectedItem (TwoWay).</summary>
    [Fact]
    public async Task Drive_page_is_locked_while_isos_are_read()
    {
        var main = Main();
        await main.Drive.Refresh.ExecuteAsync(null);
        await main.Drive.SelectAsync(main.Drive.Drives[0]);
        _backend.PrepareGate = new TaskCompletionSource();

        var reading = main.Games.AddPathsAsync([@"C:\isos"]);
        Assert.True(main.Drive.IsLocked);
        Assert.False(main.Drive.Refresh.CanExecute(null));
        Assert.False(main.Drive.UseFolderCommand.CanExecute(null));

        _backend.PrepareGate.SetResult();
        await reading;
        Assert.False(main.Drive.IsLocked);
        Assert.Single(main.Games.Pending);
    }

    private static ListBox Bound(MainViewModel main)
    {
        var list = new ListBox { DataContext = main.Drive };
        list.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(DriveViewModel.Drives)));
        list.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty,
            new Binding(nameof(DriveViewModel.Selected)) { Mode = BindingMode.TwoWay });
        return list;
    }
}
