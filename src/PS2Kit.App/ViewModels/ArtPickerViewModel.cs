using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Services;
using PS2Kit.Core.Art;
using PS2Kit.Core.Games;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Escolher artes" window. For a game already on the drive, Salvar writes the changed slots to ART\
/// (slots that already had art stay as they are unless the user moved the arrows). For a game still in the list,
/// Salvar only remembers the choice; it is written right after the game is copied.
/// </summary>
public sealed partial class ArtPickerViewModel : ObservableObject
{
    private readonly IArtService _art;
    private readonly IDialogService _dialogs;
    private readonly string? _driveRoot;
    private readonly string _artKey;
    private readonly ArtSelection? _previous;
    private readonly Action<ArtSelection>? _onPendingSave;
    private readonly CancellationTokenSource _cts = new();
    // Kept apart: the source is disposed when the window closes, and a load or a save still running goes on asking the token.
    private readonly CancellationToken _closed;
    private bool _cancelled;

    private ArtPickerViewModel(IArtService art, IDialogService dialogs, GameCode code, string title,
        string? driveRoot, ArtSelection? previous, Action<ArtSelection>? onPendingSave,
        string? artKey = null, bool sharedWithOtherCopy = false)
    {
        _closed = _cts.Token;
        _artKey = artKey ?? code.Value;
        SharedNotice = sharedWithOtherCopy ? Strings.Art_SharedNotice : null;
        _art = art;
        _dialogs = dialogs;
        Code = code;
        GameTitle = title;
        _driveRoot = driveRoot;
        _previous = previous;
        _onPendingSave = onPendingSave;
    }

    public static ArtPickerViewModel ForInstalled(IArtService art, IDialogService dialogs, GameCode code, string title, string driveRoot,
        string? artKey = null, bool sharedWithOtherCopy = false) =>
        new(art, dialogs, code, title, driveRoot, null, null, artKey, sharedWithOtherCopy);

    public static ArtPickerViewModel ForPending(IArtService art, IDialogService dialogs, GameCode code, string title,
        ArtSelection? previous, Action<ArtSelection> onSave) =>
        new(art, dialogs, code, title, null, previous, onSave);

    public GameCode Code { get; }
    public string GameTitle { get; }
    public string Heading => $"{GameTitle} · {Code.Value}";
    /// <summary>Line under the heading when another copy of the game shares these files; null otherwise.</summary>
    public string? SharedNotice { get; }
    public bool IsPendingGame => _driveRoot is null;

    public ObservableCollection<ArtSlotViewModel> Slots { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial bool IsLoading { get; private set; } = true;
    [ObservableProperty] public partial string? Message { get; private set; }

    /// <summary>Raised when the window should close (saved successfully).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Raised after art was written to the drive (even partly), so lists can refresh.</summary>
    public event EventHandler? Saved;

    public ArtSlotViewModel Slot(ArtType slot) => Slots.First(s => s.Slot == slot);

    public async Task LoadAsync(CancellationToken ct = default)
    {
        IsLoading = true;
        Message = Strings.Art_Looking;
        IReadOnlyDictionary<ArtType, IReadOnlyList<ArtOption>> options;
        string? problem = null;
        try
        {
            var lookup = await _art.LookupAsync(Code, ct);
            options = lookup.Options;
            // Slots that could not be checked: the internet, not the lack of art.
            if (lookup.Unreachable.Count > 0) problem = options.Count == 0 ? Strings.Art_Offline : Strings.Art_SomeUnchecked;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            options = new Dictionary<ArtType, IReadOnlyList<ArtOption>>();
            problem = ErrorReporter.Banner(e, Strings.Art_SearchFailed);   // recorded; the window still opens for images of the computer
        }

        // Off the screen thread: it looks for sixteen files on the stick.
        IReadOnlyDictionary<ArtType, string> onDrive = _driveRoot is { } root
            ? await Task.Run(() => _art.FindOnDrive(_artKey, root))
            : new Dictionary<ArtType, string>();

        Slots.Clear();
        foreach (var type in ArtLabels.Order)
        {
            var list = options.TryGetValue(type, out var l) ? l : [];
            var slot = new ArtSlotViewModel(type, list, onDrive.GetValueOrDefault(type), _art, _dialogs.PickImage, _closed, canDelete: _driveRoot is not null);
            Slots.Add(slot);
            if (_previous?.LocalImages.TryGetValue(type, out var local) == true) { slot.UseLocal(local); continue; }
            var preferred = type == ArtType.SCR2 && list.Count > 1 ? 1 : 0;
            if (_previous?.Chosen.TryGetValue(type, out var chosen) == true)
                preferred = IndexOf(list, chosen);
            else if (slot.CurrentPath is not null)
                preferred = -1;
            slot.Start(preferred);
        }
        IsLoading = false;
        Message = problem ?? (options.Count == 0 ? Strings.Art_NoneFound : null);
    }

    private static int IndexOf(IReadOnlyList<ArtOption> list, ArtOption option)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i].Source == option.Source) return i;
        return 0;
    }

    /// <summary>What Salvar would write: shown downloadable options (except slots left on the drive's own image) and local images.</summary>
    public ArtSelection CurrentSelection()
    {
        var chosen = new Dictionary<ArtType, ArtOption>();
        var local = new Dictionary<ArtType, string>();
        var deleted = new HashSet<ArtType>();
        foreach (var s in Slots)
        {
            if (s.IsMarkedForDelete) deleted.Add(s.Slot);
            else if (s.ShowsLocal) local[s.Slot] = s.LocalPath!;
            else if (s.SelectedOption is { } o) chosen[s.Slot] = o;
        }
        return new ArtSelection(chosen, local, deleted);
    }

    private bool CanSave() => !IsLoading;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        // Achado no pendrive real (01/12/2026): Tela 1 avançada até a captura que já estava na Tela 2
        // gravou as duas iguais, e o OPL mostra a mesma imagem duas vezes.
        // The two files are compared off the screen thread (they are read whole, maybe from the stick).
        var (same, first, second) = ScreensToCompare();
        if ((same || await Task.Run(() => SameFileBytes(first, second))) && !_dialogs.Confirm(Strings.Art_SameScreens)) return;

        var selection = CurrentSelection();
        if (_driveRoot is null)
        {
            _onPendingSave?.Invoke(selection);
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        Message = Strings.Art_Saving;
        IReadOnlyList<ArtType> missing;
        try
        {
            missing = await selection.ApplyAsync(_art, _artKey, _driveRoot, _closed);
        }
        catch (OperationCanceledException)
        {
            // The window was closed while saving: part of the art may already be on the stick, so the lists refresh all the same.
            Saved?.Invoke(this, EventArgs.Empty);
            return;
        }
        Saved?.Invoke(this, EventArgs.Empty);
        if (missing.Count == 0)
        {
            Message = null;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            Message = string.Format(Format.Culture, Strings.Art_SaveFailed, ArtLabels.Join(missing));
        }
    }

    /// <summary>
    /// True when Tela 1 and Tela 2 would end up with the same picture: the same downloadable option, or
    /// image files with identical bytes (e.g. one slot on the drive's own image, the other on the option it came from).
    /// </summary>
    public bool ScreensLookTheSame()
    {
        var (same, first, second) = ScreensToCompare();
        return same || SameFileBytes(first, second);
    }

    /// <summary>What the screen knows without reading files: the same option on both (Same), or the two files left to compare (null: nothing to compare).</summary>
    private (bool Same, string? First, string? Second) ScreensToCompare()
    {
        var scr = Slots.FirstOrDefault(s => s.Slot == ArtType.SCR);
        var scr2 = Slots.FirstOrDefault(s => s.Slot == ArtType.SCR2);
        if (scr is null || scr2 is null || scr.IsEmpty || scr2.IsEmpty) return (false, null, null);
        if (scr.SelectedOption is { } a && scr2.SelectedOption is { } b && a.Source == b.Source) return (true, null, null);
        return (false, scr.PreviewPath, scr2.PreviewPath);
    }

    private static bool SameFileBytes(string? a, string? b)
    {
        if (a is null || b is null) return false;
        try
        {
            var fa = new FileInfo(a); var fb = new FileInfo(b);
            if (!fa.Exists || !fb.Exists || fa.Length != fb.Length) return false;
            return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Stops preview downloads and a save in course (window closed). Safe to call more than once.</summary>
    public void Cancel()
    {
        if (_cancelled) return;
        _cancelled = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
