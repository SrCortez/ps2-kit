using System.Runtime.Versioning;
using System.Net.Http;
using PS2Kit.App.Services;
using PS2Kit.Core.Art;
using PS2Kit.Core.Check;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.MemoryCards;
using PS2Kit.Core.Library;
using PS2Kit.Core.Net;
using PS2Kit.Core.Sharing;
using PS2Kit.Core.Ul;

namespace PS2Kit.App.Tests;

/// <summary>
/// The switch of the network library and what the real backend does there, on real files of the test's own temporary
/// folder (a fake Recycle Bin, no network, no disk of the person).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NetworkLibraryBackendTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-netlib-" + Guid.NewGuid().ToString("N"));
    private readonly string _games;
    private readonly string _lib;
    private readonly Bin _bin = new();
    private bool _switchOn = true;
    private readonly NetworkFolder _folder;

    /// <summary>Real answers of Windows, except that the temporary folder counts as an internal disk.</summary>
    private sealed class TempFacts : IFolderFacts
    {
        private readonly WindowsFolderFacts _real = new(new NoDisks());
        public DriveType TypeOf(string root) => DriveType.Fixed;
        public string? PhysicalVolumeOf(string folder) => _real.PhysicalVolumeOf(folder);
        public string? RealPathOf(string folder) => _real.RealPathOf(folder);
        public bool IsLink(string path) => _real.IsLink(path);
        public DiskPlace PlaceOf(string folder) => DiskPlace.Internal;
        public bool Exists(string folder) => _real.Exists(folder);
        public IReadOnlyList<string> Entries(string folder) => _real.Entries(folder);
        public bool IsReadOnly(string folder) => _real.IsReadOnly(folder);
        public InsideProblem? ProblemInside(string folder) => _real.ProblemInside(folder);
    }

    private sealed class NoDisks : IDiskCatalog
    {
        public IReadOnlyList<DiskInfo> List() => [];
    }

    private sealed class Bin : IRecycleBin
    {
        public List<string> Sent { get; } = [];
        public void Send(string path)
        {
            Sent.Add(path);
            File.Delete(path);   // the test's own file: the bin itself is not under test here
        }
    }

    private sealed class NoNetwork : IHttpSource
    {
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) => throw new HttpRequestException("sem rede nos testes");
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new HttpRequestException("sem rede nos testes");
    }

    public NetworkLibraryBackendTests()
    {
        _games = Directory.CreateDirectory(Path.Combine(_dir, "Acervo PS2")).FullName;
        _lib = Directory.CreateDirectory(Path.Combine(_dir, "PS2Rede")).FullName;
        _folder = new NetworkLibrary(new TempFacts()).Accept(_lib, Limits());
    }

    public void Dispose()
    {
        // Windows may still hold a folder for a moment after the junctions and files inside are gone: try a few times.
        for (var i = 0; i < 20 && Directory.Exists(_dir); i++)
        {
            try { Directory.Delete(_dir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
        }
    }

    private NetworkLibraryLimits Limits() => new([], [], [_games]);

    private WriteRules Rules() => new(() => _switchOn ? _folder : null, new NetworkLibrary(new TempFacts()), Limits, _bin, () => [_games]);

    private GamesBackend Backend()
    {
        var http = new NoNetwork();
        var cache = Path.Combine(_dir, "cache");
        var titles = new SharedTitles(ct => TitleDatabase.LoadAsync(http, cache, ct), () => DateTimeOffset.UtcNow);
        var catalog = new ArtCatalog(http, cache);
        var rules = Rules();
        var installer = new ArtInstaller(http, cache) { FilesFor = rules.FilesFor };
        // Wired as the program does (App.xaml.cs).
        var vmcs = new VmcStore(_ => 1);
        return new GamesBackend(titles, catalog, catalog, installer, () => _games,
            configStore: new GameConfigStore(vmcs) { FilesFor = rules.FilesFor }, vmcStore: vmcs, rules: rules);
    }

    private string Original(string name = "Jogo (BR).iso")
    {
        var path = Path.Combine(_games, name);
        File.WriteAllBytes(path, [1, 2, 3, 4, 5, 6, 7, 8]);
        return path;
    }

    private static PendingGame Pending(string iso, SourceKind kind = SourceKind.Iso) =>
        new(iso, new DiscInfo(new GameCode("SLUS_215.03"), DiscMedia.DVD, 8, true, iso, kind), "Jogo", DiscMedia.DVD, CopyMode.WholeIso, null, null);

    private DriveTarget Target => DriveTarget.FromRoot(_lib);

    [Fact]
    public void The_switch_is_on_in_debug_off_in_release_and_has_its_own_option()
    {
#if DEBUG
        Assert.True(PendingFeatures.Current.NetworkLibrary);
#else
        Assert.False(PendingFeatures.Current.NetworkLibrary);
#endif
        var hidden = new PendingFeatures(false);
        Assert.Equal("--biblioteca-de-rede", PendingFeatures.NetworkLibrarySwitch);
        Assert.False(PendingFeatures.For([], hidden).NetworkLibrary);
        Assert.False(PendingFeatures.For(["--hd-interno", "--pasta-teste"], hidden).NetworkLibrary);
        Assert.True(PendingFeatures.For(["--BIBLIOTECA-DE-REDE"], hidden).NetworkLibrary);
        // Each option shows only its own function.
        Assert.False(PendingFeatures.For(["--biblioteca-de-rede"], hidden).InternalHdd);
        Assert.False(PendingFeatures.For(["--hd-interno"], hidden).NetworkLibrary);
    }

    [Fact]
    public async Task The_super_nintendo_section_never_writes_in_the_library()
    {
        var http = new NoNetwork();
        var snes = new SnesBackend(new PS2Kit.Core.Apps.AppCenter(http, Path.Combine(_dir, "cache"), () => DateTimeOffset.UtcNow, superNintendo: true),
            new ArtInstaller(http, Path.Combine(_dir, "arte"), new WpfArtConverter()), Rules(), () => new PS2Kit.Core.Settings.AppSettings(null, null, true, false, true), _ => { },
            Path.Combine(_dir, "dados"));
        var config = snes.ReadConfig(_lib);
        config.VideoMode = 2;

        Assert.Throws<NetworkLibraryException>(() => snes.WriteConfig(_lib, config));
        await Assert.ThrowsAsync<NetworkLibraryException>(() => snes.WriteAsync(_lib, [], null, CancellationToken.None));
        await Assert.ThrowsAsync<NetworkLibraryException>(() => snes.InstallCoverAsync(_lib, "SN_JOGO.ELF", Path.Combine(_dir, "capa.png")));
        Assert.False(Directory.Exists(Path.Combine(_lib, "snes9x")));
        Assert.False(Directory.Exists(Path.Combine(_lib, "APPS")));
        Assert.False(Directory.Exists(Path.Combine(_lib, "ART")));

        // A stick is not the library: the settings go there.
        var stick = Directory.CreateDirectory(Path.Combine(_dir, "pendrive")).FullName;
        snes.WriteConfig(stick, config);
        Assert.Equal(2, snes.ReadConfig(stick).VideoMode);
    }

    [Fact]
    public void With_the_switch_off_a_saved_library_is_just_a_folder_of_the_pc()
    {
        _switchOn = false;
        var rules = Rules();
        Assert.Null(rules.Library);
        Assert.False(rules.IsLibrary(_lib));
        Assert.Same(PermanentFiles.Instance, rules.FilesFor(_lib));
        Assert.Null(rules.WhyNot(_lib, TargetAction.Convert));
    }

    [Fact]
    public void With_the_switch_on_the_library_is_known_by_its_path()
    {
        var rules = Rules();
        Assert.True(rules.IsLibrary(_lib + @"\"));
        Assert.True(rules.IsLibrary(_lib.ToUpperInvariant()));
        Assert.False(rules.IsLibrary(_games));
        Assert.IsType<RecycledFiles>(rules.FilesFor(_lib));
        Assert.Equal(Strings.Net_NoSplit, rules.WhyNot(_lib, TargetAction.SplitForOldOpl));
        Assert.Equal(Strings.Net_NoConvert, rules.WhyNot(_lib, TargetAction.Convert));
        Assert.Equal(Strings.Net_NoPs1, rules.WhyNot(_lib, TargetAction.Ps1));
        Assert.Null(rules.WhyNot(_games, TargetAction.Convert));
    }

    [Fact]
    public async Task Adding_a_game_gives_it_a_second_name_and_the_original_does_not_change()
    {
        var original = Original();
        var before = File.GetLastWriteTimeUtc(original);
        var backend = Backend();
        Assert.False(backend.MustCopyToLibrary(Pending(original), Target));

        var result = await backend.AddAsync(Pending(original), Target, new HashSet<ArtType>(), new Progress<CopyProgress>(), default, copyAllowed: false);

        Assert.StartsWith(Path.Combine(_lib, "DVD"), result.FinalPath);
        Assert.True(GameLink.IsSameFile(original, result.FinalPath));
        Assert.Equal(Path.GetFileName(original), Path.GetFileName(Directory.GetFiles(_games).Single()));
        Assert.Equal(before, File.GetLastWriteTimeUtc(original));
        Assert.Equal(LinkState.OriginalInGamesFolder, backend.LinkStateOf(_lib, Installed(result.FinalPath)));
    }

    [Fact]
    public async Task A_package_or_disc_or_old_opl_or_zso_conversion_is_refused_before_anything()
    {
        var original = Original();
        var backend = Backend();
        var package = Pending(original, SourceKind.Package);
        await Assert.ThrowsAsync<NetworkLibraryException>(() =>
            backend.AddAsync(package, Target, new HashSet<ArtType>(), new Progress<CopyProgress>(), default, copyAllowed: true));
        await Assert.ThrowsAsync<NetworkLibraryException>(() =>
            backend.AddAsync(Pending(original) with { OldOpl = true }, Target, new HashSet<ArtType>(), new Progress<CopyProgress>(), default, true));
        await Assert.ThrowsAsync<NetworkLibraryException>(() => backend.PrepareAsync([original], Target, oldOpl: false, zso: true, default));
        Assert.False(Directory.Exists(Path.Combine(_lib, "DVD")) && Directory.EnumerateFiles(Path.Combine(_lib, "DVD")).Any());
    }

    private static InstalledGame Installed(string path) =>
        new(new GameCode("SLUS_215.03"), "Jogo", GameStorage.IsoDvd, path, 8, []);

    [Fact]
    public async Task Removing_a_game_takes_only_its_name_in_the_library()
    {
        var original = Original();
        var backend = Backend();
        var added = await backend.AddAsync(Pending(original), Target, new HashSet<ArtType>(), new Progress<CopyProgress>(), default, false);
        var game = Installed(added.FinalPath);

        var lines = backend.Delete(_lib, backend.PlanDelete(_lib, game, [game]));

        Assert.Empty(lines);
        Assert.False(File.Exists(added.FinalPath));
        Assert.Empty(_bin.Sent);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], File.ReadAllBytes(original));
    }

    [Fact]
    public async Task A_game_whose_original_is_gone_goes_to_the_recycle_bin()
    {
        var original = Original();
        var backend = Backend();
        var added = await backend.AddAsync(Pending(original), Target, new HashSet<ArtType>(), new Progress<CopyProgress>(), default, false);
        File.Delete(original);
        var game = Installed(added.FinalPath);
        Assert.Equal(LinkState.OnlyCopy, backend.LinkStateOf(_lib, game));

        backend.Delete(_lib, backend.PlanDelete(_lib, game, [game]));

        Assert.Equal([added.FinalPath], _bin.Sent);
    }

    [Fact]
    public async Task Closed_functions_refuse_in_the_library_and_change_nothing()
    {
        var backend = Backend();
        var ul = new InstalledGame(new GameCode("SLUS_215.03"), "Jogo", GameStorage.Ul, Path.Combine(_lib, UlCfgFile.FileName), 8, []);
        Assert.Equal(Strings.Net_UlOnlyListed, Assert.Throws<NetworkLibraryException>(() => backend.Rename(_lib, ul, "Outro")).Message);
        Assert.Equal(Strings.Net_UlOnlyListed, Assert.Throws<NetworkLibraryException>(() => backend.Delete(_lib, new DeletePlan(ul, [], [], [], null))).Message);
        Assert.Equal(Strings.Net_NoSplit, Assert.Throws<NetworkLibraryException>(() => backend.DeleteOrphanUlParts(_lib)).Message);
        var ps1 = new InstalledGame(null, "Jogo", GameStorage.Ps1, Path.Combine(_lib, "POPS", "Jogo.VCD"), 8, []);
        Assert.Equal(Strings.Net_NoPs1, Assert.Throws<NetworkLibraryException>(() => backend.RenamePs1(_lib, ps1, "Outro")).Message);
        // Correções prontas de PS1 (stage 16): not even read there.
        Assert.Equal(Strings.Net_NoPs1, Assert.Throws<NetworkLibraryException>(() => backend.Ps1FixStatus(_lib, ps1)).Message);
        var plan = new PS2Kit.Core.Ps1.Ps1FixPlan("x", null!, [], [], [], null, null, [], null, null, 0, null);
        Assert.Equal(Strings.Net_NoPs1, Assert.Throws<NetworkLibraryException>(() => backend.ApplyPs1Fix(_lib, ps1, plan, default)).Message);
        Assert.Equal(Strings.Net_NoPs1, Assert.Throws<NetworkLibraryException>(() => backend.UndoPs1Fix(_lib, ps1)).Message);
        await Assert.ThrowsAsync<NetworkLibraryException>(() => backend.ConvertAsync(Target, Installed(Path.Combine(_lib, "DVD", "x.iso")), new Progress<CopyProgress>(), default));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_lib));
    }

    [Fact]
    public async Task The_inside_of_a_memory_card_stays_closed_in_the_library()
    {
        var vmc = new VmcStore(_ => 1);
        var store = new MemoryCardStore(_ => 1, _ => long.MaxValue, () => DateTimeOffset.UtcNow);
        var titles = new SharedTitles(_ => throw new HttpRequestException("sem rede nos testes"), () => DateTimeOffset.UtcNow);
        var backend = new MemoryCardBackend(vmc, store, titles, Rules());
        var pc = Path.Combine(_dir, "save.psu");

        var e = await Assert.ThrowsAsync<NetworkLibraryException>(() => backend.ImportAsync(_lib, "Jogo.bin", "", pc, false, default));
        Assert.Equal(Strings.Net_NoMemoryCards, e.Message);
        await Assert.ThrowsAsync<NetworkLibraryException>(() => backend.RestorePreviousAsync(_lib, "Jogo.bin"));
        await Assert.ThrowsAsync<NetworkLibraryException>(() => backend.BringAsync(pc, _lib, "Jogo", default));
        await Assert.ThrowsAsync<NetworkLibraryException>(() => backend.OpenAsync(_lib, "Jogo.bin", default));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_lib));
    }

    [Fact]
    public void A_library_that_moved_stops_every_write_with_its_own_text()
    {
        var backend = Backend();
        Directory.Delete(_lib);
        var e = Assert.Throws<NetworkLibraryException>(() => backend.Scan(_lib));
        Assert.Contains("Não achei a biblioteca de rede", e.Message);
        Assert.False(Directory.Exists(_lib));
    }

    [Fact]
    public void Only_safe_check_fixes_run_in_the_library()
    {
        var rules = Rules();
        rules.RequireCheckFix(_lib, new CheckFix(FixKind.CreateFolder, null, Path.Combine(_lib, "DVD"), "Criar DVD"));
        Assert.Throws<CheckFixException>(() => rules.RequireCheckFix(_lib, new CheckFix(FixKind.ConvertArt, null, Path.Combine(_lib, "ART"), "Converter")));
        Assert.Throws<CheckFixException>(() => rules.RequireCheckFix(_lib, new CheckFix(FixKind.RepairUl, null, Path.Combine(_lib, "ul.cfg"), "Consertar")));
        // A pendrive is not the library's business.
        rules.RequireCheckFix(_games, new CheckFix(FixKind.ConvertArt, null, Path.Combine(_games, "ART"), "Converter"));
    }

    /// <summary>Makes <paramref name="where"/> (inside the library) a junction to <paramref name="target"/>; only in the test's own folder.</summary>
    private static void Junction(string where, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(where)!);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", where, target])
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(where), "mklink /J falhou");
    }

    /// <summary>Names, sizes, dates and bytes of every file of a folder, and the names of its folders.</summary>
    private static List<string> Snapshot(string folder) =>
        [.. new DirectoryInfo(folder).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .OrderBy(f => f.FullName, StringComparer.Ordinal)
            .Select(f => f is FileInfo file
                ? $"{Path.GetRelativePath(folder, file.FullName)}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{Convert.ToHexString(File.ReadAllBytes(file.FullName))}"
                : Path.GetRelativePath(folder, f.FullName) + "\\")];

    public static TheoryData<string> LinkPlaces => new() { "DVD", "CD", "ART", "CFG", "CHT", "VMC", @"DVD\sub" };

    // Correction round of stage 12: a junction made inside the library let the program rename, move and remove what it
    // points to. Now the rule refuses the whole library while any folder inside it is a link, before reading or writing.
    [Theory]
    [MemberData(nameof(LinkPlaces))]
    public async Task A_link_inside_the_library_stops_every_write_and_the_outside_stays_identical(string where)
    {
        var outside = Directory.CreateDirectory(Path.Combine(_dir, "Fora")).FullName;
        foreach (var name in new[] { "Jogo.iso", "Jogo.iso.part", "SLUS_215.03.cfg", "SLUS_215.03.cht", "SLUS_215.03_COV.png", "Cartao.bin", "Cartao.bin.part" })
            File.WriteAllBytes(Path.Combine(outside, name), System.Text.Encoding.UTF8.GetBytes(name));
        var original = Original();
        var backend = Backend();
        var at = Path.Combine(_lib, where);
        Junction(at, outside);
        var before = Snapshot(outside);
        var originalBefore = File.GetLastWriteTimeUtc(original);
        var game = new InstalledGame(new GameCode("SLUS_215.03"), "Jogo", where == "CD" ? GameStorage.IsoCd : GameStorage.IsoDvd,
            Path.Combine(at, "Jogo.iso"), 8, ["COV"], HasConfig: true, HasCheats: true);
        var code = new GameCode("SLUS_215.03");
        var link = string.Format(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), NetworkLibrary.LinkInsideText, at);
        var rules = Rules();

        var acts = new List<Func<Task>>
        {
            () => Task.FromResult(backend.Scan(_lib)),
            () => { backend.Rename(_lib, game, "Outro"); return Task.CompletedTask; },
            () => Task.FromResult(backend.Delete(_lib, StickGameEdits.PlanDelete(_lib, game, [game]))),
            () => backend.AddAsync(Pending(original), Target, new HashSet<ArtType>(), new Progress<CopyProgress>(), default, copyAllowed: true),
            () => { backend.SaveConfig(_lib, code, new GameSettings { CompatModes = 1 }); return Task.CompletedTask; },
            () => { backend.RemoveConfig(_lib, code); return Task.CompletedTask; },
            () => { backend.SaveCheats(_lib, code, "Jogo", [new Cheat("Vida", ["10000000 00000001"])]); return Task.CompletedTask; },
            () => Task.FromResult(backend.UpgradeConfigs(_lib, [code])),
            () => backend.CreateVmcAsync(_lib, "Novo", 8, default),
            () => Task.FromResult(backend.DeleteLeftovers(_lib,
                [new Leftover(LeftoverKind.Art, Path.Combine(at, "SLUS_215.03_COV.png"), 1, true), new Leftover(LeftoverKind.Vmc, Path.Combine(at, "Cartao.bin"), 1, true)])),
            () => backend.FillArtAsync(_lib, [game], null, default),
            () =>
            {
                var fix = new CheckFix(FixKind.MoveFile, Path.Combine(at, "Jogo.iso"), Path.Combine(at, "Novo.iso"), "Mover");
                rules.RequireCheckFix(_lib, fix);
                DriveCheckFixer.Apply(_lib, fix, rules.FilesFor(_lib));
                return Task.CompletedTask;
            },
        };
        for (var i = 0; i < acts.Count; i++)
        {
            var e = await Assert.ThrowsAsync<NetworkLibraryException>(acts[i]);
            Assert.True(e.Message == link, $"ato {i}: {e.Message}");
        }

        Assert.Equal(before, Snapshot(outside));
        Assert.Empty(_bin.Sent);
        Assert.Equal(originalBefore, File.GetLastWriteTimeUtc(original));
        Assert.Equal(1, GameLink.NameCount(original));
    }

    [Fact]
    public void The_library_by_another_spelling_is_the_library_and_refuses_writes_with_its_own_text()
    {
        var other = Path.Combine(_dir, "Atalho");
        Junction(other, _lib);   // outside the library: another way to write the same folder
        var rules = Rules();
        Assert.True(rules.IsLibrary(other));
        var e = Assert.Throws<NetworkLibraryException>(() => rules.Require(other));
        Assert.Equal(string.Format(PS2Kit.App.Format.Culture, Strings.Net_OtherSpelling, _folder.Path), e.Message);
        Assert.Equal(Strings.Net_NoSplit, rules.WhyNot(other, TargetAction.SplitForOldOpl));

        // A folder inside the library (or holding it) chosen as a target writes nothing there.
        var inside = Directory.CreateDirectory(Path.Combine(_lib, "DVD")).FullName;
        Assert.False(rules.IsLibrary(inside));
        Assert.Equal(Strings.Net_TargetNests, Assert.Throws<NetworkLibraryException>(() => rules.Require(inside)).Message);
        Assert.Equal(Strings.Net_TargetNests, Assert.Throws<NetworkLibraryException>(() => rules.Require(_dir)).Message);
        rules.Require(_games);   // a folder apart from it is not the library's business
        Directory.Delete(other);
    }

    [Fact]
    public void The_library_item_shows_the_file_system_of_its_disk()
    {
        var item = Rules().DriveItem()!;
        Assert.Equal(new DriveInfo(Path.GetPathRoot(_lib)!).DriveFormat, item.FileSystem);
    }
}
