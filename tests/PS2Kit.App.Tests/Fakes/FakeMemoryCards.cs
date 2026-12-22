using PS2Kit.App.Services;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>The memory card side of the program, in memory: no stick, no file.</summary>
public sealed class FakeMemoryCardBackend : IMemoryCardBackend
{
    public List<VmcEntry> CardList { get; } = [];
    public Dictionary<string, MemoryCardContents> Contents { get; } = new();
    public Dictionary<string, Exception> OpenErrors { get; } = new();
    public List<string> Opened { get; } = [];

    /// <summary>When set for a card, its opening waits for this task (to answer late).</summary>
    public Dictionary<string, Task> OpenGates { get; } = new();

    public Dictionary<string, string> Titles { get; } = new();
    public Exception? TitlesError { get; set; }

    public List<(string Root, string Card, string Folder, string Destination)> Exports { get; } = [];
    public Exception? ExportError { get; set; }

    public IReadOnlyList<VmcEntry> Cards(string root) => CardList.ToList();

    public async Task<MemoryCardContents> OpenAsync(string root, string card, CancellationToken ct)
    {
        Opened.Add(card);
        if (OpenGates.TryGetValue(card, out var gate)) await gate;
        if (OpenErrors.TryGetValue(card, out var e)) throw e;
        return Contents[card];
    }

    public Task<ITitleLookup> TitlesAsync(CancellationToken ct) =>
        TitlesError is { } e ? Task.FromException<ITitleLookup>(e) : Task.FromResult<ITitleLookup>(new DictionaryTitles(Titles));

    private sealed class DictionaryTitles(Dictionary<string, string> titles) : ITitleLookup
    {
        public string? Find(GameCode code) => titles.GetValueOrDefault(code.Value);
    }

    public Task ExportAsync(string root, string card, string folder, string destination, CancellationToken ct)
    {
        Exports.Add((root, card, folder, destination));
        return ExportError is { } e ? Task.FromException(e) : Task.CompletedTask;
    }

    public Dictionary<string, McIncoming> Incoming { get; } = new();
    public Exception? InspectError { get; set; }

    /// <summary>When set, reading a save file waits for this task.</summary>
    public Task? InspectGate { get; set; }

    public async Task<McIncoming> InspectAsync(string path, CancellationToken ct)
    {
        if (InspectGate is { } gate) await gate;
        if (InspectError is { } e) throw e;
        return Incoming[path];
    }

    public List<(string Root, string Card, string Fingerprint, string Path, bool Replace)> Imports { get; } = [];
    public Exception? ImportError { get; set; }

    /// <summary>When set, an import waits for this task (to see the window while it writes).</summary>
    public Task? ImportGate { get; set; }

    public async Task ImportAsync(string root, string card, string fingerprint, string path, bool replace, CancellationToken ct)
    {
        Imports.Add((root, card, fingerprint, path, replace));
        if (ImportGate is { } gate) await gate;
        if (ImportError is { } e) throw e;
    }

    public List<(string Root, string Card)> Restores { get; } = [];
    public Exception? RestoreError { get; set; }

    public string? RestoreResult { get; set; }

    public Task<string?> RestorePreviousAsync(string root, string card)
    {
        Restores.Add((root, card));
        return RestoreError is { } e ? Task.FromException<string?>(e) : Task.FromResult(RestoreResult);
    }

    public List<McStuck> Recover { get; } = [];
    public IReadOnlyList<McStuck> CardsToRecover(string root) => Recover.ToList();

    public List<(string Path, string Root, string Name)> Brings { get; } = [];
    public Exception? BringError { get; set; }

    /// <summary>Runs when a bring succeeds (a test adds the new card to the list here).</summary>
    public Action<string>? OnBring { get; set; }

    public Task<VmcEntry> BringAsync(string pcsx2Path, string root, string newName, CancellationToken ct)
    {
        Brings.Add((pcsx2Path, root, newName));
        if (BringError is { } e) return Task.FromException<VmcEntry>(e);
        OnBring?.Invoke(newName);
        return Task.FromResult(new VmcEntry(newName, 8, true, false));
    }

    public List<(string Root, string Card, string Destination)> Sends { get; } = [];
    public Exception? SendError { get; set; }

    public Task SendAsync(string root, string card, string destination, CancellationToken ct)
    {
        Sends.Add((root, card, destination));
        return SendError is { } e ? Task.FromException(e) : Task.CompletedTask;
    }

    // ---- helpers for the tests ----

    public static McSave Save(string folder, string? title = null, bool damaged = false, int sizeKb = 10, bool hasFolders = false)
    {
        GameCode? code = folder.Length >= 12 && GameCode.TryParse(folder.Substring(2, 10), out var c) ? c : null;
        return new McSave(folder, title, code, sizeKb, new DateTimeOffset(2026, 12, 1, 21, 0, 0, TimeSpan.FromHours(9)), 2, damaged, hasFolders);
    }

    public void Add(string name, params McSave[] saves) => Add(name, true, saves);

    public void Add(string name, bool canWrite, params McSave[] saves)
    {
        CardList.Add(new VmcEntry(name, 8, true, false));
        Contents[name] = new MemoryCardContents(name, 8, saves, 7412, 8001, canWrite, null, "hash-" + name);
    }
}
