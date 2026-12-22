using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Services;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The drive box on top of Jogos and Atualizar pendrive: removable drives and USB hard drives that are ready, or a folder used as a test drive. Read only:
/// nothing is formatted and nothing is written here.
/// </summary>
public sealed partial class DriveViewModel : ObservableObject
{
    private readonly IDriveService _drives;
    private readonly IDialogService _dialogs;
    private Task _applying = Task.CompletedTask;

    // True while this class rebuilds Drives: a bound ListBox pushes Selected = null when the selected item leaves
    // the list, which must not be taken as "no drive" (it would erase the games to add and the OPL choice).
    private bool _updatingList;

    // Root of the drive last handed to the Games screen (null = none). Reselect compares against this, not against
    // Selected, because a bound list may already have set Selected to null while the list was being rebuilt.
    private string? _appliedRoot;

    private int _reads;
    private bool _refreshWhenUnlocked;

    public DriveViewModel(IDriveService drives, IDialogService dialogs)
    {
        _drives = drives;
        _dialogs = dialogs;
        // Concurrent readings are allowed: one that hangs must not block the next.
        Refresh = new AsyncRelayCommand(RefreshAsync, () => !IsLocked, AsyncRelayCommandOptions.AllowConcurrentExecutions);
    }

    /// <summary>
    /// "Usar pasta (teste)…" turns any folder of the PC into "the pendrive", which is outside the rule of writing only on
    /// USB/SD. The distributed program hides it: it shows in a development build, or when started with <c>--pasta-teste</c>.
    /// </summary>
    public bool ShowTestFolder { get; init; }

    /// <summary>
    /// The network library as an item of the list (stage 12), read off the screen thread; null while the function is hidden
    /// or no folder is kept. It always goes last and is only chosen by a click.
    /// </summary>
    public Func<DriveChoice?>? NetworkItem { get; init; }

    public ObservableCollection<DriveChoice> Drives { get; } = new();

    /// <summary>Set by <see cref="MainViewModel"/>: receives the chosen drive (null when none).</summary>
    public Func<DriveTarget?, Task>? TargetChanged { get; set; }

    [ObservableProperty] public partial DriveChoice? Selected { get; set; }
    [ObservableProperty] public partial string? Message { get; private set; }

    /// <summary>Why the box is locked, when another screen holds the stick (set by <see cref="MainViewModel"/>); null otherwise.</summary>
    [ObservableProperty] public partial string? LockedText { get; set; }

    [ObservableProperty] public partial bool IsLoading { get; private set; }

    /// <summary>True while games are read or copied, or a disk is formatted or tested: the drive cannot change.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseFolderCommand))]
    public partial bool IsLocked { get; set; }

    partial void OnIsLockedChanged(bool value)
    {
        Refresh.NotifyCanExecuteChanged();
        if (!value && _refreshWhenUnlocked) _ = RefreshAsync();
    }

    public IAsyncRelayCommand Refresh { get; }

    // True while only the free space shown for the chosen drive is being updated: not a new choice.
    private bool _updatingSpace;

    /// <summary>
    /// Shows the free space just read from <paramref name="target"/> on its item (it shrinks with each game written).
    /// Only the text changes: the choice stays and the stick is not read again.
    /// </summary>
    public void ShowFreeSpace(DriveTarget? target)
    {
        if (target is null) return;
        var i = Drives.ToList().FindIndex(d => SameRoot(d.Root, target.Root));
        if (i < 0 || Drives[i].FreeBytes == target.FreeBytes) return;
        var old = Drives[i];
        var fresh = old with { FreeBytes = target.FreeBytes };
        var wasChosen = Equals(Selected, old);
        _updatingList = true;
        _updatingSpace = true;
        try
        {
            Drives[i] = fresh;
            if (wasChosen) Selected = fresh;
        }
        finally
        {
            _updatingList = false;
            _updatingSpace = false;
        }
    }

    private static bool SameRoot(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    partial void OnSelectedChanged(DriveChoice? value)
    {
        OpenInExplorerCommand.NotifyCanExecuteChanged();
        if (_updatingSpace) return;
        if (_updatingList && value is null) return;
        _applying = ApplyAsync(value);
    }

    /// <summary>Selects a drive and waits until the Games screen has read it.</summary>
    public Task SelectAsync(DriveChoice? choice)
    {
        if (Equals(Selected, choice)) return _applying;
        Selected = choice;
        return _applying;
    }

    /// <summary>Never faults: the task is kept but nobody awaits it in the app, so any failure becomes a pt-BR message.</summary>
    private async Task ApplyAsync(DriveChoice? choice)
    {
        try
        {
            DriveTarget? target = null;
            if (choice is not null)
            {
                try
                {
                    target = _drives.GetTarget(choice.Root);
                    Message = null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Message = ErrorReporter.Banner(e, Strings.Drive_ApplyFailed);
                }
            }
            _appliedRoot = target is null ? null : choice!.Root;
            if (TargetChanged is { } notify) await notify(target);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Message = ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Drive_ApplyFailed);
        }
    }

    /// <summary>What the drive at <paramref name="root"/> is now (file system, free space); null when it cannot be read. Blocking.</summary>
    public DriveTarget? ReadTarget(string root)
    {
        try
        {
            return _drives.GetTarget(root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Reads the drives off the UI thread. Never faults. A reading that ends after a newer one is discarded.</summary>
    public async Task RefreshAsync()
    {
        _refreshWhenUnlocked = false;
        var read = ++_reads;
        IsLoading = true;
        IReadOnlyList<DriveChoice>? found = null;
        try
        {
            found = await Task.Run(() =>
            {
                var drives = _drives.GetDrives();
                return NetworkItem?.Invoke() is { } library ? [.. drives, library] : drives;
            });
        }
        catch (Exception)
        {
            // Told below.
        }
        if (read != _reads) return;
        IsLoading = false;
        if (IsLocked)
        {
            // Something started using the drives meanwhile: changing the chosen one now would pull it from under that.
            _refreshWhenUnlocked = true;
            return;
        }
        if (found is null)
        {
            Message = Strings.Drive_ListFailed;
            return;
        }

        var keepFolder = Drives.FirstOrDefault(d => d.IsFolder);
        var previous = Selected;
        _updatingList = true;
        try
        {
            Drives.Clear();
            foreach (var d in found) Drives.Add(d);
            if (keepFolder is not null) Drives.Add(keepFolder);
        }
        finally { _updatingList = false; }

        Message = !found.Any(d => !d.IsNetworkLibrary) && keepFolder is null ? (ShowTestFolder ? Strings.Drive_NoneFoundOrFolder : Strings.Drive_NoneFound) : null;
        Reselect(previous);
    }

    /// <summary>
    /// A disk was formatted, or may have been: nothing read from it before is worth keeping, so a choice on it is undone
    /// (which also clears the games to add) and it leaves the list. Other drives are not affected.
    /// </summary>
    /// <param name="refresh">Read the drives again as soon as they are unlocked; false when the disk may still be in use.</param>
    public void Forget(IReadOnlyList<string> roots, bool refresh)
    {
        bool IsThere(string? root) => root is not null && roots.Contains(Path.GetPathRoot(root), StringComparer.OrdinalIgnoreCase);

        _reads++; // a reading on its way may have seen the old contents
        IsLoading = false;
        var wasChosen = IsThere(_appliedRoot) || IsThere(Selected?.Root);
        _updatingList = true;
        try
        {
            foreach (var old in Drives.Where(d => IsThere(d.Root)).ToList()) Drives.Remove(old);
        }
        finally { _updatingList = false; }
        if (wasChosen) Reselect(null);
        _refreshWhenUnlocked = refresh;
        if (!refresh) Message = Strings.Drive_RefreshAfterFailure;
    }

    /// <summary>
    /// After the list was rebuilt: selects the item with the same root again (fresh free space; the Games screen keeps
    /// its list because the root did not change), or clears the selection when that drive is gone.
    /// </summary>
    private void Reselect(DriveChoice? previous)
    {
        var again = previous is null ? null
            : Drives.FirstOrDefault(d => string.Equals(d.Root, previous.Root, StringComparison.OrdinalIgnoreCase));
        if (again is null)
        {
            // The drive is gone. If the list already pushed Selected = null (ignored while rebuilding), there is no
            // change event left to fire, so tell the Games screen explicitly.
            if (Selected is not null) Selected = null;
            else if (_appliedRoot is not null) _applying = ApplyAsync(null);
            return;
        }
        if (Equals(Selected, again))
        {
            // Same value: no change event, but a bound list may have dropped its selection; push it back.
            OnPropertyChanged(nameof(Selected));
            if (!string.Equals(_appliedRoot, again.Root, StringComparison.OrdinalIgnoreCase)) _applying = ApplyAsync(again);
            return;
        }
        Selected = again;
    }

    private bool CanOpenInExplorer() => Selected is not null;

    /// <summary>Shows the root of the chosen drive in the Explorer. Only opens: nothing is written.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenInExplorer))]
    private void OpenInExplorer()
    {
        if (Selected is { } drive) _dialogs.OpenFolder(drive.Root);
    }

    private bool CanUseFolder() => ShowTestFolder && !IsLocked;

    [RelayCommand(CanExecute = nameof(CanUseFolder))]
    private async Task UseFolderAsync()
    {
        var folder = _dialogs.PickFolder(Strings.Drive_PickTestFolder);
        if (folder is null) return;
        DriveTarget target;
        try
        {
            // Off the screen thread: a folder on a slow or sleeping disk would freeze the window.
            target = await Task.Run(() => _drives.GetTarget(folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Message = ErrorReporter.Banner(e, Strings.Drive_FolderFailed);
            return;
        }
        if (IsLocked) return;   // another screen took the stick while the folder was read
        var choice = new DriveChoice(target.Root, "", DriveChoice.FileSystemName(target.FileSystem), target.FreeBytes, 0, IsFolder: true);
        _updatingList = true;
        try
        {
            foreach (var old in Drives.Where(d => d.IsFolder).ToList()) Drives.Remove(old);
            Drives.Add(choice);
        }
        finally { _updatingList = false; }
        if (Equals(Selected, choice)) OnPropertyChanged(nameof(Selected)); // same folder again: re-show the selection
        await SelectAsync(choice);
    }
}
