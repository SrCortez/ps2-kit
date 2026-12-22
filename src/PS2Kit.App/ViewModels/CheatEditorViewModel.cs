using PS2Kit.App.Errors;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;

namespace PS2Kit.App.ViewModels;

/// <summary>One cheat of the editor: its name and its codes as text, one code per line.</summary>
/// <param name="body">The lines of the file with their comments (see <see cref="Cheat.Body"/>), carried along so saving keeps them.</param>
public sealed partial class CheatItem(string name, string codesText, IReadOnlyList<string>? body = null) : ObservableObject
{
    public IReadOnlyList<string>? Body { get; } = body;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Display))]
    public partial string Name { get; set; } = name;

    [ObservableProperty] public partial string CodesText { get; set; } = codesText;

    /// <summary>What the list shows: the name, or a hint while it is still empty.</summary>
    public string Display => string.IsNullOrWhiteSpace(Name) ? Strings.Cheats_NoName : Name.Trim();
}

/// <summary>
/// The cheat editor window: the list of cheats of one game, with paste and import. It only edits a copy; the caller writes
/// <see cref="Result"/> when the window closes with Salvar.
/// </summary>
public sealed partial class CheatEditorViewModel : ObservableObject
{
    /// <summary>Largest file "Importar arquivo…" reads; a cheat file is a few KB, anything bigger is the wrong file.</summary>
    public const int MaxImportBytes = 1024 * 1024;

    private readonly Func<string?> _pickFile;
    private readonly Func<string, string?> _readFile;
    private readonly Func<string, bool> _confirm;
    private readonly Func<CancellationToken, Task<WideCheatAnswer>>? _findWide;
    private readonly string _wideSource;
    private readonly bool _cheatsStartAlone;

    /// <param name="title">The game's name.</param>
    /// <param name="pickFile">The "open file" window; the chosen path or null.</param>
    /// <param name="readFile">Reads the chosen file as text; throws <see cref="InvalidDataException"/> (message ready to show) or an IO error.</param>
    /// <param name="confirm">The Yes/No question "replace the list or add to it?"; Yes replaces.</param>
    /// <param name="findWide">Looks for the widescreen cheat of this game; null hides the button.</param>
    /// <param name="wideSource">Where it comes from, shown with the cheat.</param>
    /// <param name="cheatsStartAlone">The game turns every cheat on by itself, without asking on the PS2.</param>
    public CheatEditorViewModel(string title, GameCode code, CheatParse current, Func<string?> pickFile,
        Func<string, string?> readFile, Func<string, bool>? confirm = null,
        Func<CancellationToken, Task<WideCheatAnswer>>? findWide = null, string wideSource = "", bool cheatsStartAlone = false)
    {
        _pickFile = pickFile;
        _readFile = readFile;
        _confirm = confirm ?? (_ => false);
        _findWide = findWide;
        _wideSource = wideSource;
        _cheatsStartAlone = cheatsStartAlone;
        WindowTitle = string.Format(Format.Culture, Strings.Cheats_Title, title, code.Value);
        foreach (var c in current.Cheats) Items.Add(ToItem(c));
        Items.CollectionChanged += OnItemsChanged;
        foreach (var i in Items) i.PropertyChanged += OnItemChanged;
        Selected = Items.FirstOrDefault();
    }

    public string WindowTitle { get; }

    public string RawWarning => Strings.Cheats_RawWarning;

    public ObservableCollection<CheatItem> Items { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(MoveUpCommand), nameof(MoveDownCommand))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial CheatItem? Selected { get; set; }

    /// <summary>What the right half says while no cheat is selected (an empty list: how to start); null while one is.</summary>
    public string? EmptyText => Selected is not null ? null : Items.Count == 0 ? Strings.Cheats_EmptyHint : Strings.Cheats_PickHint;

    /// <summary>"N linhas não viraram cheat" (or why nothing was added) after paste or import; null otherwise.</summary>
    [ObservableProperty] public partial string? Notice { get; private set; }

    /// <summary>The small paste area under the list is open.</summary>
    [ObservableProperty] public partial bool IsPasteOpen { get; set; }

    /// <summary>The text of the paste area.</summary>
    [ObservableProperty] public partial string PasteBox { get; set; } = "";

    /// <summary>Why the list cannot be written now (the message of <see cref="CheatFile.Problem"/>), shown above Salvar; null when it can.</summary>
    public string? Problem => CheatFile.Problem(Result);

    /// <summary>Not a blocker: OPL loads at most 255 code lines among the cheats switched ON, so a longer file needs "Escolher no PS2".</summary>
    public string? LongNote => Result.Sum(c => c.Codes.Count) > CheatFile.MaxCodeLines ? Strings.Cheats_ManyLines : null;

    public bool HasProblem => Problem is not null;

    /// <summary>An empty list can be saved too: it deletes the file (after asking).</summary>
    public bool CanSave => Problem is null;

    /// <summary>What the window currently says, as cheats to write: names trimmed, valid codes normalized to <c>XXXXXXXX YYYYYYYY</c>.</summary>
    public IReadOnlyList<Cheat> Result =>
        [.. Items.Select(i => new Cheat(i.Name.Trim(), [.. CodeLines(i.CodesText).Select(NormalizeCode)], i.Body))];

    private static CheatItem ToItem(Cheat c) => new(c.Name, string.Join("\r\n", c.Codes), c.Body);

    private static IEnumerable<string> CodeLines(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    private static string NormalizeCode(string line)
    {
        var digits = line.Replace(" ", "");
        return digits.Length == 16 && digits.All(Uri.IsHexDigit) ? (digits[..8] + " " + digits[8..]).ToUpperInvariant() : line;
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null) foreach (CheatItem i in e.OldItems) i.PropertyChanged -= OnItemChanged;
        if (e.NewItems is not null) foreach (CheatItem i in e.NewItems) i.PropertyChanged += OnItemChanged;
        OnPropertyChanged(nameof(EmptyText));
        Changed();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e) => Changed();

    private void Changed()
    {
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(HasProblem));
        OnPropertyChanged(nameof(LongNote));
        OnPropertyChanged(nameof(CanSave));
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    // ---- The list

    [RelayCommand]
    private void Add()
    {
        var item = new CheatItem("", "");
        Items.Add(item);
        Selected = item;
    }

    private bool CanDelete() => Selected is not null && Items.Contains(Selected);

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (Selected is not { } item) return;
        var i = Items.IndexOf(item);
        Items.RemoveAt(i);
        Selected = Items.Count == 0 ? null : Items[Math.Min(i, Items.Count - 1)];
    }

    private bool CanMoveUp() => Selected is { } s && Items.IndexOf(s) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp()
    {
        if (Selected is not { } s) return;
        var i = Items.IndexOf(s);
        if (i > 0) Items.Move(i, i - 1);
        Changed();
    }

    private bool CanMoveDown() => Selected is { } s && Items.IndexOf(s) is var i && i >= 0 && i < Items.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown()
    {
        if (Selected is not { } s) return;
        var i = Items.IndexOf(s);
        if (i >= 0 && i < Items.Count - 1) Items.Move(i, i + 1);
        Changed();
    }

    // ---- Paste and import

    [RelayCommand]
    private void ShowPaste() => IsPasteOpen = !IsPasteOpen;

    /// <summary>Reads cheats from <paramref name="text"/> (the OPL's own reading rules) and adds them to the list or replaces it.</summary>
    [RelayCommand]
    private void PasteText(string? text)
    {
        if (!Apply(ParseAskingToSplit(text ?? ""))) return;
        PasteBox = "";
        IsPasteOpen = false;
    }

    /// <summary>Same, from a file the user picks (<c>.cht</c> or <c>.txt</c>).</summary>
    [RelayCommand]
    private void ImportFile()
    {
        var path = _pickFile();
        if (path is null) return;
        string? text;
        try
        {
            text = _readFile(path);
        }
        catch (InvalidDataException e) { Notice = ErrorReporter.DoText(e); return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notice = Strings.Cheats_ReadFailed; return; }
        if (text is null) { Notice = Strings.Cheats_ReadFailed; return; }
        Apply(ParseAskingToSplit(text));
    }

    /// <summary>Widescreen codes kept inside the Mastercode could never be switched off on the PS2: offers to put them apart.</summary>
    private CheatParse ParseAskingToSplit(string text)
    {
        var parsed = CheatFile.Parse(text);
        return WideCheatFile.HasGluedMaster(text, parsed) && _confirm(Strings.Wide_AskSplit) ? WideCheatFile.SplitMaster(parsed) : parsed;
    }

    /// <summary>True when something was added. A non-empty list is asked about: Sim replaces it, Não adds the new cheats at the end.</summary>
    private bool Apply(CheatParse parsed)
    {
        Notice = null;
        if (parsed.Cheats.Count == 0) { Notice = Strings.Cheats_NothingFound; return false; }

        var replace = Items.Count > 0 && _confirm(Strings.Cheats_AskReplace);
        if (replace) Items.Clear();
        CheatItem? first = null;
        foreach (var c in parsed.Cheats)
        {
            var item = ToItem(c);
            Items.Add(item);
            first ??= item;
        }
        Selected = first;
        Notice = parsed.Ignored switch
        {
            0 => null,
            1 => Strings.Cheats_IgnoredOne,
            var n => string.Format(Format.Culture, Strings.Cheats_IgnoredMany, n),
        };
        return true;
    }

    /// <summary>
    /// Reads a cheat file (see <see cref="CheatFile.Decode"/>). Throws <see cref="InvalidDataException"/> with a message ready to show
    /// when it is over <see cref="MaxImportBytes"/>; IO errors are left to the caller.
    /// </summary>
    public static string ReadCheatFile(string path)
    {
        if (new FileInfo(path).Length > MaxImportBytes) throw new InvalidDataException(Strings.Cheats_FileTooBig);
        return CheatFile.Decode(File.ReadAllBytes(path));
    }
}
