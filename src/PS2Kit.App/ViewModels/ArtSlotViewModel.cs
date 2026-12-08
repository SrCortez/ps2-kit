using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
        : _index >= 0 ? string.Format(Format.PtBr, Strings.Art_Position, _index + 1, Count)
        : LocalPath is not null ? WithOptionCount(Strings.Art_FromComputer)
        : CurrentPath is not null ? WithOptionCount(Strings.Art_OnDrive)
        : Strings.Art_None;

    /// <summary>What a screen reader announces for the slot (WPF uses ToString for it).</summary>
    public override string ToString() => $"{Label}, {Caption}";

    /// <summary>"no pendrive · 3 opções": tells the user the arrows lead to downloadable alternatives.</summary>
    private string WithOptionCount(string where) => Count switch
    {
        0 => where,
        1 => $"{where} · {Strings.Art_OneOption}",
        _ => $"{where} · {string.Format(Format.PtBr, Strings.Art_Options, Count)}",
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
            IsLoadingPreview = false;
            PreviewPath = LocalPath ?? CurrentPath;
            PreviewLoad = Task.CompletedTask;
            return;
        }
        PreviewPath = null;
        IsLoadingPreview = true;
        PreviewLoad = LoadPreviewAsync(Options[index], version);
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
