using CommunityToolkit.Mvvm.ComponentModel;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The "Conferir cópia" window: what is being read, the progress, the MD5 of the game on the stick and what it says
/// about the library copy. The caller (<see cref="GamesViewModel"/>) fills it while the window is open; the window
/// only shows it and cancels.
/// </summary>
public sealed partial class HashViewModel : ObservableObject
{
    private readonly CancellationTokenSource _cts = new();
    private bool _released;

    /// <param name="title">The game's name.</param>
    /// <param name="copy">Puts text on the clipboard; the real window sets it when the caller gave none.</param>
    public HashViewModel(string title, Action<string>? copy = null)
    {
        Token = _cts.Token;
        Title = string.Format(Format.Culture, Strings.Hash_WindowTitle, title);
        CopyAction = copy;
    }

    public string Title { get; }

    /// <summary>Puts text on the clipboard (<see cref="System.Windows.Clipboard.SetText(string)"/> in the real window).</summary>
    public Action<string>? CopyAction { get; set; }

    /// <summary>0 to 100.</summary>
    [ObservableProperty] public partial double Progress { get; set; }

    [ObservableProperty] public partial string StageText { get; set; } = "";

    /// <summary>The MD5 of the game on the stick, lowercase; empty until it is known.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand))]
    public partial string Md5 { get; set; } = "";

    /// <summary>What the comparison (or the refusal, or the cancellation) says; empty while running.</summary>
    [ObservableProperty] public partial string ResultText { get; set; } = "";

    /// <summary>The MD5 is being calculated (also while the library copy is read).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    [NotifyCanExecuteChangedFor(nameof(ChooseListCommand))]
    [NotifyCanExecuteChangedFor(nameof(DownloadListCommand))]
    public partial bool IsRunning { get; set; }

    // ---- Redump (the list the person downloads from the site and chooses here; the program never downloads it)

    /// <summary>What the Redump list says about this copy, or how to get the list; empty while running and after a cancel.</summary>
    [ObservableProperty] public partial string RedumpText { get; set; } = "";

    /// <summary>"Lista de …, com … discos."; empty without a list.</summary>
    [ObservableProperty] public partial string RedumpListText { get; set; } = "";

    /// <summary>A list was chosen before: the button says "Trocar a lista…".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChooseListText))]
    public partial bool HasRedumpList { get; set; }

    public string ChooseListText => HasRedumpList ? Strings.Hash_RedumpChange : Strings.Hash_RedumpChoose;

    /// <summary>Asks for the list file and compares again with the MD5 already known; set by the caller.</summary>
    public Func<Task>? ChooseListAction { get; set; }

    /// <summary>Downloads the list (from libretro-database) and compares again with the MD5 already known; set by the caller.</summary>
    public Func<Task>? DownloadListAction { get; set; }

    [RelayCommand(CanExecute = nameof(CanUseRedump))]
    private Task ChooseList() => ChooseListAction?.Invoke() ?? Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanDownloadList))]
    private Task DownloadList() => DownloadListAction?.Invoke() ?? Task.CompletedTask;

    private bool CanUseRedump() => !IsRunning && ChooseListAction is not null;
    private bool CanDownloadList() => !IsRunning && DownloadListAction is not null;

    /// <summary>The label of the window's button: "Cancelar" while running, "Fechar" after.</summary>
    public string ActionText => IsRunning ? Strings.Hash_Cancel : Strings.Hash_Close;

    /// <summary>Cancelled by <see cref="CancelCommand"/> (or by closing the window while it runs).</summary>
    public CancellationToken Token { get; }

    /// <summary>Stops the calculation; the caller then says so in <see cref="ResultText"/>. Does nothing when it is not running.</summary>
    [RelayCommand]
    private void Cancel()
    {
        if (IsRunning && !_released) _cts.Cancel();
    }

    /// <summary>The window closed: stops the calculation, if it still runs, and lets go of the cancellation source. Safe to call twice.</summary>
    public void Release()
    {
        if (_released) return;
        _released = true;
        _cts.Cancel();
        _cts.Dispose();
    }

    /// <summary>"Não consegui copiar…" when the clipboard was busy; empty otherwise.</summary>
    [ObservableProperty] public partial string CopyMessage { get; private set; } = "";

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private void Copy()
    {
        try
        {
            CopyAction?.Invoke(Md5);
            CopyMessage = "";
        }
        catch (ExternalException)
        {
            CopyMessage = Strings.Hash_CopyFailed; // another program holds the clipboard
        }
    }

    private bool CanCopy() => Md5.Length > 0;
}
