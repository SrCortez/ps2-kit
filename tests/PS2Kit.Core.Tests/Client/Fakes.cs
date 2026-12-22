using PS2Kit.Core.Art;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Client;

/// <summary>Volume reader that never touches a real drive.</summary>
public sealed class FakeVolumeReader : IVolumeReader
{
    public TargetFileSystem FileSystem { get; set; } = TargetFileSystem.Fat32;
    public long TotalBytes { get; set; } = 32_000_000_000;
    public long FreeBytes { get; set; } = 10_000_000_000;
    public uint? Serial { get; set; } = 0x1234ABCD;
    public string Label { get; set; } = "PS2";
    public bool NotReady { get; set; }

    /// <summary>Called before each read, to change the stick at an exact moment.</summary>
    public Action? BeforeRead { get; set; }

    public StickFacts Read(string root)
    {
        BeforeRead?.Invoke();
        if (NotReady) throw new IOException("A unidade não está pronta. Confira se o pendrive está conectado e tente de novo.");
        return new StickFacts(root, Label, FileSystem, TotalBytes, FreeBytes, Serial);
    }
}

/// <summary>Title lookup from a dictionary of codes to titles.</summary>
public sealed class FakeTitles : ITitleLookup
{
    private readonly Dictionary<string, string> _titles = new(StringComparer.OrdinalIgnoreCase);

    public FakeTitles() { }
    public FakeTitles(params (string Code, string Title)[] titles)
    {
        foreach (var (c, t) in titles) _titles[c] = t;
    }

    public string? Find(GameCode code) => _titles.TryGetValue(code.Value, out var t) ? t : null;
}

/// <summary>Disk numbers by path prefix (longest prefix wins); anything not mapped is "unknown".</summary>
public sealed class FakeDiskOfPath : IDiskOfPath
{
    private readonly List<(string Prefix, int? Disk)> _map = [];

    public FakeDiskOfPath Map(string prefix, int? disk)
    {
        _map.Add((Path.GetFullPath(prefix), disk));
        return this;
    }

    public int? DiskNumberOf(string path)
    {
        var full = Path.GetFullPath(path);
        var best = _map.Where(m => full.StartsWith(m.Prefix, StringComparison.OrdinalIgnoreCase))
                       .OrderByDescending(m => m.Prefix.Length).FirstOrDefault();
        return best.Prefix is null ? null : best.Disk;
    }
}

/// <summary>Thrown from <c>AfterSave</c> to simulate the program dying right after a save.</summary>
public sealed class SimulatedCrash() : Exception("queda simulada");

/// <summary>
/// Format step that never touches a disk: on <see cref="FormatStepOutcome.Formatted"/> it empties the stick folder,
/// changes the serial of the <see cref="FakeVolumeReader"/> and hands back the same root.
/// </summary>
public sealed class FakeFormatStep(FakeVolumeReader volumes, string root) : IFormatStep
{
    public int Calls { get; private set; }
    public uint NewSerial { get; set; } = 0x2222_2222;

    /// <summary>What to answer; null = <c>Formatted(root)</c>.</summary>
    public FormatStepOutcome? Outcome { get; set; }

    public bool Cancel { get; set; }

    /// <summary>The formatted volume answers without a serial (Windows could not read it), with no exception.</summary>
    public bool SerialUnreadable { get; set; }

    /// <summary>Runs at the moment of the call, before anything is erased (to check what exists then).</summary>
    public Action? OnCall { get; set; }

    public Task<FormatStepOutcome> RunAsync(IProgress<global::PS2Kit.Core.Formatting.FormatProgress> progress, CancellationToken ct)
    {
        Calls++;
        OnCall?.Invoke();
        if (Cancel) throw new OperationCanceledException();
        var outcome = Outcome ?? new FormatStepOutcome.Formatted(root);
        if (outcome is FormatStepOutcome.Formatted f)
        {
            foreach (var d in Directory.GetDirectories(f.NewRoot)) Directory.Delete(d, true);
            foreach (var file in Directory.GetFiles(f.NewRoot)) File.Delete(file);
            volumes.Serial = SerialUnreadable ? null : NewSerial;
        }
        return Task.FromResult(outcome);
    }
}

/// <summary>Game adder whose behaviour each test sets; records every call.</summary>
public sealed class FakeGameAdder : IGameAdder
{
    public List<IReadOnlyList<string>> Prepared { get; } = [];
    public List<global::PS2Kit.Core.Games.PendingGame> Added { get; } = [];

    /// <summary>Titles of the last <c>PrepareAsync</c> call (null when none were passed).</summary>
    public IReadOnlyDictionary<string, string>? LastTitles { get; private set; }

    public Func<IReadOnlyList<string>, DriveTarget, IReadOnlyList<global::PS2Kit.Core.Games.PendingGame>>? Prepare { get; set; }
    public Func<global::PS2Kit.Core.Games.PendingGame, DriveTarget, global::PS2Kit.Core.Games.GameAddResult>? Add { get; set; }

    public Task<IReadOnlyList<global::PS2Kit.Core.Games.PendingGame>> PrepareAsync(IReadOnlyList<string> isoPaths, DriveTarget target,
        IReadOnlyDictionary<string, string>? titles, CancellationToken ct)
    {
        Prepared.Add(isoPaths);
        LastTitles = titles;
        return Task.FromResult(Prepare?.Invoke(isoPaths, target) ?? []);
    }

    public Task<global::PS2Kit.Core.Games.GameAddResult> AddAsync(global::PS2Kit.Core.Games.PendingGame game, DriveTarget target,
        IProgress<CopyProgress> progress, CancellationToken ct)
    {
        Added.Add(game);
        if (Add is null) throw new InvalidOperationException("FakeGameAdder.Add não foi configurado neste teste.");
        return Task.FromResult(Add(game, target));
    }
}

/// <summary>Art filler that installs nothing by default (every missing type is "not found"); records every call.</summary>
public sealed class FakeArtFiller : IArtFiller
{
    public List<(GameCode Code, string Root, IReadOnlySet<global::PS2Kit.Core.Art.ArtType> Missing)> Filled { get; } = [];
    public List<(GameCode Code, string Root, ManualArt Art)> Applied { get; } = [];

    public Func<GameCode, IReadOnlySet<global::PS2Kit.Core.Art.ArtType>, global::PS2Kit.Core.Art.ArtResult>? Fill { get; set; }

    /// <summary>The types that could not be written by <see cref="ApplyAsync"/>; null = every chosen type was written.</summary>
    public Func<GameCode, ManualArt, IReadOnlyList<global::PS2Kit.Core.Art.ArtType>>? Apply { get; set; }

    /// <summary>The game names given to the title overload of <see cref="FillMissingAsync(GameCode, string?, string, IReadOnlySet{global::PS2Kit.Core.Art.ArtType}, CancellationToken)"/>.</summary>
    public List<string?> Titles { get; } = [];

    public Task<global::PS2Kit.Core.Art.ArtResult> FillMissingAsync(GameCode code, string? title, string driveRoot,
        IReadOnlySet<global::PS2Kit.Core.Art.ArtType> missing, CancellationToken ct)
    {
        Titles.Add(title);
        return FillMissingAsync(code, driveRoot, missing, ct);
    }

    public Task<global::PS2Kit.Core.Art.ArtResult> FillMissingAsync(GameCode code, string driveRoot,
        IReadOnlySet<global::PS2Kit.Core.Art.ArtType> missing, CancellationToken ct)
    {
        Filled.Add((code, driveRoot, missing));
        return Task.FromResult(Fill?.Invoke(code, missing) ?? new global::PS2Kit.Core.Art.ArtResult([], missing.ToList(), []));
    }

    public Task<IReadOnlyList<global::PS2Kit.Core.Art.ArtType>> ApplyAsync(GameCode code, string driveRoot, ManualArt art, CancellationToken ct)
    {
        Applied.Add((code, driveRoot, art));
        return Task.FromResult(Apply?.Invoke(code, art) ?? []);
    }
}

/// <summary>PS1 adder that writes nothing; records every call in order in <see cref="Log"/> (which tests may share).</summary>
public sealed class FakePs1Adder(List<string>? log = null) : IPs1Adder
{
    private static readonly Ps1AssetSet Assets = new("pop.elf", "iox.pak", "usbd.irx", "usbhdfsd.irx");

    public List<string> Log { get; } = log ?? [];
    public int EnsureCalls { get; private set; }
    public List<bool> SharedExFat { get; } = [];
    public List<string> Installed { get; } = [];
    public List<(GameCode Code, string ArtKey, string Root)> Art { get; } = [];

    /// <summary>Thrown by <see cref="EnsureAssetsAsync"/> when set.</summary>
    public Exception? AssetFailure { get; set; }

    /// <summary>What <see cref="InstallAsync"/> answers or throws; null = written, contiguous, with the game's code.</summary>
    public Func<Ps1Game, Ps1Written>? Install { get; set; }

    /// <summary>What <see cref="FillArtAsync"/> answers; null = every type installed.</summary>
    public Func<GameCode, string, ArtResult>? FillArt { get; set; }

    public Task<Ps1AssetSet> EnsureAssetsAsync(CancellationToken ct)
    {
        EnsureCalls++;
        Log.Add("ps1:assets");
        if (AssetFailure is not null) throw AssetFailure;
        return Task.FromResult(Assets);
    }

    public Task WriteSharedAsync(string root, Ps1AssetSet a, bool exFat, CancellationToken ct)
    {
        SharedExFat.Add(exFat);
        Log.Add("ps1:shared");
        return Task.CompletedTask;
    }

    public Task<Ps1Written> InstallAsync(Ps1Game g, string root, Ps1AssetSet a, IProgress<CopyProgress> p, CancellationToken ct)
    {
        Installed.Add(g.Key);
        Log.Add("ps1:install:" + g.Name);
        return Task.FromResult(Install?.Invoke(g)
            ?? new Ps1Written(Ps1Names.ElfName(g), Path.Combine(root, "APPS", g.OplTitle), g.Code, false));
    }

    /// <summary>What <see cref="Inspect"/> answers, by game key; missing = the game's own code, whole, with a cover.</summary>
    public Dictionary<string, Ps1Inspection> Inspections { get; } = new(StringComparer.Ordinal);

    /// <summary>The keys of the games inspected, in order.</summary>
    public List<string> InspectCalls { get; } = [];

    public Ps1Inspection Inspect(Ps1Game g, string root)
    {
        InspectCalls.Add(g.Key);
        Log.Add("ps1:inspect:" + g.Name);
        return Inspections.TryGetValue(g.Key, out var found) ? found : new Ps1Inspection(g.Code, false, true);
    }

    public Task<ArtResult> FillArtAsync(GameCode code, string artKey, string root, CancellationToken ct)
    {
        Art.Add((code, artKey, root));
        Log.Add("ps1:art:" + artKey);
        return Task.FromResult(FillArt?.Invoke(code, artKey) ?? new ArtResult(Enum.GetValues<ArtType>(), [], []));
    }
}
