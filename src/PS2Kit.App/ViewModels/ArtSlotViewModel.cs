using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.App.Services;
using PS2Kit.Core.Art;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// One art slot in the picker. <see cref="Index"/> walks the downloadable options with ◀ ▶ (circular).
/// Index -1 is the "extra" position: the image already on the drive, or the one picked on the computer.
/// </summary>
public sealed partial class ArtSlotViewModel : ObservableObject
{
    private readonly IArtService _art;
    private readonly Func<string?> _pickImage;
    private readonly CancellationToken _ct;
    private readonly bool _canDelete;
    private int _index = -1;
    private int _previewVersion;
    // The preview of LocalPath: being made, then made. Kept, so coming back to the image does not make it again.
    private Task<LocalArtPreview>? _localPrepare;
    private LocalArtPreview? _localPreview;

    public ArtSlotViewModel(ArtType slot, IReadOnlyList<ArtOption> options, string? currentPath,
        IArtService art, Func<string?> pickImage, CancellationToken ct, bool canDelete = false)
    {
        _canDelete = canDelete;
        Slot = slot;
        Options = options;
        CurrentPath = currentPath;
        _art = art;
        _pickImage = pickImage;
        _ct = ct;
        Previous = new RelayCommand(() => Step(-1), CanStep);
        Next = new RelayCommand(() => Step(+1), CanStep);
        PickLocal = new RelayCommand(DoPickLocal);
        Delete = new RelayCommand(DoDelete, () => _canDelete && CurrentPath is not null);
    }

    public ArtType Slot { get; }
    public string Label => ArtLabels.Of(Slot);
    public IReadOnlyList<ArtOption> Options { get; }
    public int Count => Options.Count;

    /// <summary>Image already in the drive's ART folder (installed games only).</summary>
    public string? CurrentPath { get; }

    /// <summary>Image picked on the computer, if any.</summary>
    public string? LocalPath { get; private set; }

    public IRelayCommand Previous { get; }
    public IRelayCommand Next { get; }
    public IRelayCommand PickLocal { get; }
    public IRelayCommand Delete { get; }

    /// <summary>True when Salvar will delete this slot's image from the drive.</summary>
    public bool IsMarkedForDelete { get; private set; }

    /// <summary>Completes when the preview for the option shown now has been fetched (tests and the view await it).</summary>
    public Task PreviewLoad { get; private set; } = Task.CompletedTask;

    [ObservableProperty] public partial string? PreviewPath { get; private set; }
    [ObservableProperty] public partial bool IsLoadingPreview { get; private set; }
    [ObservableProperty] public partial string? PreviewError { get; private set; }

    private bool HasExtra => LocalPath is not null || CurrentPath is not null;

    /// <summary>Positions the arrows walk through: the extra image first (when there is one), then each option.</summary>
    private List<int> Positions()
    {
        var list = new List<int>(Count + 1);
        if (HasExtra) list.Add(-1);
        for (var i = 0; i < Count; i++) list.Add(i);
        return list;
    }

    public int Index
    {
        get => _index;
        set
        {
            if (!Positions().Contains(value)) throw new ArgumentOutOfRangeException(nameof(value));
            Show(value);
        }
    }

    /// <summary>True when this slot shows the image picked on the computer.</summary>
    public bool ShowsLocal => !IsMarkedForDelete && _index == -1 && LocalPath is not null;

    /// <summary>The downloadable option shown now, or null (extra image, or no art).</summary>
    public ArtOption? SelectedOption => !IsMarkedForDelete && _index >= 0 ? Options[_index] : null;

    public bool IsEmpty => Count == 0 && !HasExtra;

    public string Caption =>
        IsMarkedForDelete ? Strings.Art_WillDelete
        : _index >= 0 ? string.Format(Format.Culture, Strings.Art_Position, _index + 1, Count)
        : LocalPath is not null ? WithOptionCount(LocalCaption())
        : CurrentPath is not null ? WithOptionCount(Strings.Art_OnDrive)
        : Strings.Art_None;

    /// <summary>What a screen reader announces for the slot (WPF uses ToString for it).</summary>
    public override string ToString() => $"{Label}, {Caption}";

    /// <summary>"do computador, ajustada para 140 × 200 (cortei as beiradas)": what the stick will get from the image.</summary>
    private string LocalCaption()
    {
        if (_localPreview?.Conversion is not { Fit: not ArtFit.Untouched } c) return Strings.Art_FromComputer;
        var text = string.Format(Format.Culture, Strings.Art_FromComputerSized, c.Width, c.Height);
        return c.Fit switch
        {
            ArtFit.Cropped => $"{text} {Strings.Art_FitCropped}",
            ArtFit.Padded => $"{text} {Strings.Art_FitPadded}",
            _ => text,
        };
    }

    /// <summary>"no pendrive · 3 opções": tells the user the arrows lead to downloadable alternatives.</summary>
    private string WithOptionCount(string where) => Count switch
    {
        0 => where,
        1 => $"{where} · {Strings.Art_OneOption}",
        _ => $"{where} · {string.Format(Format.Culture, Strings.Art_Options, Count)}",
    };

    /// <summary>Initial position: <paramref name="preferred"/> when valid, else the extra image, else the first option.</summary>
    internal void Start(int preferred)
    {
        var positions = Positions();
        if (positions.Count == 0) { Show(-1); return; }
        Show(positions.Contains(preferred) ? preferred : positions[0]);
    }

    internal void UseLocal(string path)
    {
        LocalPath = path;
        _localPreview = null;
        _localPrepare = PrepareAsync(path);
        Show(-1);
        Previous.NotifyCanExecuteChanged();
        Next.NotifyCanExecuteChanged();
    }

    private bool CanStep() => IsMarkedForDelete || Positions().Count > 1;

    private void Step(int delta)
    {
        var positions = Positions();
        if (positions.Count <= 1) { if (IsMarkedForDelete) Show(_index); return; }
        var at = Math.Max(0, positions.IndexOf(_index));
        Show(positions[(at + delta + positions.Count) % positions.Count]);
    }

    private void DoPickLocal()
    {
        if (_pickImage() is { Length: > 0 } path) UseLocal(path);
    }

    private void DoDelete()
    {
        Show(-1);
        IsMarkedForDelete = true;
        PreviewPath = null;
        OnPropertyChanged(nameof(IsMarkedForDelete));
        OnPropertyChanged(nameof(Caption));
        OnPropertyChanged(nameof(ShowsLocal));
        OnPropertyChanged(nameof(SelectedOption));
        Previous.NotifyCanExecuteChanged();
        Next.NotifyCanExecuteChanged();
    }

    private void Show(int index)
    {
        var wasMarked = IsMarkedForDelete;
        IsMarkedForDelete = false;
        if (wasMarked)
        {
            OnPropertyChanged(nameof(IsMarkedForDelete));
            Previous.NotifyCanExecuteChanged();
            Next.NotifyCanExecuteChanged();
        }
        _index = index;
        OnPropertyChanged(nameof(Index));
        OnPropertyChanged(nameof(Caption));
        OnPropertyChanged(nameof(ShowsLocal));
        OnPropertyChanged(nameof(SelectedOption));
        OnPropertyChanged(nameof(IsEmpty));
        var version = ++_previewVersion;
        PreviewError = null;
        if (index < 0)
        {
            if (LocalPath is { } local && _localPreview is null && _localPrepare is { } prepare)
            {
                PreviewPath = null;
                IsLoadingPreview = true;
                PreviewLoad = ShowLocalAsync(local, prepare, version);
                return;
            }
            IsLoadingPreview = false;
            PreviewPath = _localPreview?.Path ?? LocalPath ?? CurrentPath;
            PreviewLoad = Task.CompletedTask;
            return;
        }
        PreviewPath = null;
        IsLoadingPreview = true;
        PreviewLoad = LoadPreviewAsync(Options[index], version);
    }

    // Awaited, so that a service that throws at once still comes back as a failed task.
    private async Task<LocalArtPreview> PrepareAsync(string path) => await _art.PrepareLocalAsync(Slot, path, _ct);

    /// <summary>
    /// Shows the picture the stick would get. An image that cannot be used is dropped (Salvar leaves the slot as it was) and
    /// the reason takes the place of the preview.
    /// </summary>
    private async Task ShowLocalAsync(string path, Task<LocalArtPreview> prepare, int version)
    {
        LocalArtPreview? preview = null;
        string? error;
        try
        {
            preview = await prepare;
            error = null;
        }
        catch (OperationCanceledException) { return; }
        catch (ArtConvertException e) { error = ErrorReporter.DoText(e); }   // our own text, which says what to do
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = Strings.Art_LocalUnreadable; }
        if (LocalPath != path) return;   // another image was picked meanwhile
        if (preview is not null) _localPreview = preview;
        else
        {
            LocalPath = null;
            _localPrepare = null;
            OnPropertyChanged(nameof(ShowsLocal));
            OnPropertyChanged(nameof(IsEmpty));
            Previous.NotifyCanExecuteChanged();
            Next.NotifyCanExecuteChanged();
        }
        OnPropertyChanged(nameof(Caption));
        if (version != _previewVersion) return;   // the user already moved on
        IsLoadingPreview = false;
        PreviewPath = preview?.Path;
        PreviewError = error;
    }

    private async Task LoadPreviewAsync(ArtOption option, int version)
    {
        string? path = null;
        try { path = await _art.GetPreviewAsync(option, _ct); }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException) { path = null; }
        if (version != _previewVersion) return; // the user already moved on
        IsLoadingPreview = false;
        PreviewPath = path;
        PreviewError = path is null ? Strings.Art_PreviewFailed : null;
    }
}
