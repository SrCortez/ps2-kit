using System.Windows.Controls;
using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Snes;

namespace PS2Kit.App.Tests;

/// <summary>A fake of the Super Nintendo backend: records every call, writes nothing.</summary>
public sealed class FakeSnesBackend : ISnesBackend
{
    public string? Folder { get; set; }
    public List<string?> SavedFolders { get; } = new();
    public IReadOnlyList<SnesRomInfo> Roms { get; set; } = [];
    public IReadOnlyList<SnesInstalled> Stick { get; set; } = [];
    public Snes9xConfig Config { get; set; } = Snes9xConfig.Read("");
    public PatchCheck PatchResult { get; set; } = new(true, null);

    public List<(string Root, IReadOnlyList<SnesGame> Games)> Writes { get; } = new();
    public List<(string Root, IReadOnlyList<SnesGame> Games, bool WithEmulator)> SimpleWrites { get; } = new();
    public List<(string Root, string Elf, string Image)> Covers { get; } = new();
    public List<SnesInstalled> Removes { get; } = new();
    public List<Snes9xConfig> Configs { get; } = new();
    public List<(SnesInstalled Game, string File)> Restores { get; } = new();

    /// <summary>When set, a write waits for it (after being recorded).</summary>
    public TaskCompletionSource? WriteGate { get; set; }

    public long EmulatorBytes { get; set; } = 5_108_656;
    public string SavesFolder => @"C:\dados\saves-snes";
    public string? LoadFolder() => Folder;
    public void SaveFolder(string? folder) => SavedFolders.Add(folder);
    /// <summary>When set, the reading of a folder waits for it.</summary>
    public Dictionary<string, (ManualResetEventSlim Gate, IReadOnlyList<SnesRomInfo> Roms)> SlowFolders { get; } = new();
    public Exception? WriteError { get; set; }
    public int WrittenBeforeError { get; set; }

    public bool Subfolders { get; set; } = true;
    public List<bool> SavedSubfolders { get; } = new();
    public List<(string Folder, bool Subfolders)> Scans { get; } = new();
    public bool LoadSubfolders() => Subfolders;
    public void SaveSubfolders(bool subfolders) => SavedSubfolders.Add(subfolders);

    /// <summary>The No-Intro list kept (null: none yet) and the one a download gives (null: it fails).</summary>
    public PS2Kit.Core.Redump.RedumpList? RomList { get; set; }
    public PS2Kit.Core.Redump.RedumpList? DownloadedRomList { get; set; }
    public int RomListDownloads { get; private set; }

    public PS2Kit.Core.Redump.RedumpList? LoadRomList() => RomList;

    public PS2Kit.Core.Redump.RedumpList ImportRomList(string path) => RomList = DownloadedRomList ?? throw new PS2Kit.Core.Redump.RedumpListException("x");

    public async Task<PS2Kit.Core.Redump.RedumpList> DownloadRomListAsync(CancellationToken ct)
    {
        RomListDownloads++;
        await Task.Yield();
        return RomList = DownloadedRomList ?? throw new System.Net.Http.HttpRequestException("sem internet");
    }

    public IReadOnlyList<SnesRomInfo> Scan(string folder, bool subfolders, CancellationToken ct = default)
    {
        lock (Scans) Scans.Add((folder, subfolders));
        if (!SlowFolders.TryGetValue(folder, out var slow)) return Roms;
        slow.Gate.Wait(TimeSpan.FromSeconds(10));
        return slow.Roms;
    }
    public IReadOnlyList<SnesInstalled> ReadStick(string root) => Stick;

    public async Task<IReadOnlyList<SnesInstalled>> WriteAsync(string root, IReadOnlyList<SnesGame> games, IProgress<double>? progress, CancellationToken ct,
        Action<SnesInstalled>? written = null)
    {
        Writes.Add((root, games));
        if (WriteGate is { } gate) await gate.Task;
        var done = games.Take(WriteError is null ? games.Count : WrittenBeforeError).Select((g, i) => new SnesInstalled(g.Title,
            Path.Combine(root, "APPS", "SNES - " + g.Title), $"SN_JOGO{i}.ELF", Path.Combine(root, "SNES", g.Rom.FileName), null)).ToList();
        foreach (var game in done) written?.Invoke(game);
        return WriteError is { } error ? throw error : done;
    }

    public Task<int> WriteSimpleAsync(string root, IReadOnlyList<SnesGame> games, bool withEmulator, IProgress<double>? progress, CancellationToken ct)
    {
        SimpleWrites.Add((root, games, withEmulator));
        return Task.FromResult(games.Count);
    }

    public Task InstallCoverAsync(string root, string elfName, string imagePath)
    {
        Covers.Add((root, elfName, imagePath));
        return Task.CompletedTask;
    }

    /// <summary>Every call of the automatic covers, with the games asked.</summary>
    public List<IReadOnlyList<SnesCoverRequest>> AutoCoverCalls { get; } = new();

    /// <summary>The answer of the automatic covers; by default the base has none of the games.</summary>
    public Func<IReadOnlyList<SnesCoverRequest>, SnesCoverReport>? AutoCoverAnswer { get; set; }

    public Exception? AutoCoverError { get; set; }

    public Task<SnesCoverReport> AutoCoversAsync(string root, IReadOnlyList<SnesCoverRequest> games, CancellationToken ct)
    {
        AutoCoverCalls.Add(games);
        if (AutoCoverError is { } error) throw error;
        return Task.FromResult(AutoCoverAnswer?.Invoke(games) ?? new SnesCoverReport(0, games.Count, 0));
    }

    public Task<IReadOnlyList<string>> RemoveAsync(string root, SnesInstalled game, CancellationToken ct)
    {
        Removes.Add(game);
        return Task.FromResult<IReadOnlyList<string>>([]);
    }

    public Snes9xConfig ReadConfig(string root) => Config;
    public void WriteConfig(string root, Snes9xConfig config) => Configs.Add(config);
    public IReadOnlyList<string> BackupSaves(string root, IReadOnlyList<SnesInstalled> games) => [];

    public string? RestoreSave(string root, SnesInstalled game, string backupFile)
    {
        Restores.Add((game, backupFile));
        return null;
    }

    public List<string> PatchChecks { get; } = new();

    public PatchCheck CheckPatch(string patchPath, SnesRomInfo rom)
    {
        PatchChecks.Add(patchPath);
        return PatchResult;
    }

    // ---- the catalogue of translations (stage 15)

    public TranslationList Catalog { get; set; } = TranslationList.Unavailable;
    public int CatalogCalls { get; private set; }
    /// <summary>When set, the catalogue arrives only when it is completed.</summary>
    public TaskCompletionSource<TranslationList>? CatalogGate { get; set; }
    public List<CatalogTranslation> Downloads { get; } = new();
    /// <summary>When set, a download waits for it (after being recorded), and stops at the token.</summary>
    public TaskCompletionSource? DownloadGate { get; set; }

    /// <summary>The file had already arrived when the person cancelled: the download ends well anyway.</summary>
    public bool IgnoresCancel { get; set; }
    public Exception? DownloadError { get; set; }
    public PatchFile Downloaded { get; set; } = new(@"C:\dados\cache\traducoes\abc.ips", "Tradução de teste.\nObrigado!");
    public List<Uri> Pages { get; } = new();

    public Task<TranslationList> TranslationsAsync(CancellationToken ct)
    {
        CatalogCalls++;
        return CatalogGate?.Task ?? Task.FromResult(Catalog);
    }

    public async Task<PatchFile> DownloadTranslationAsync(CatalogTranslation translation, IProgress<double>? progress, CancellationToken ct)
    {
        Downloads.Add(translation);
        progress?.Report(0.5);
        if (DownloadGate is { } gate) await gate.Task.WaitAsync(IgnoresCancel ? default : ct);
        return DownloadError is { } error ? throw error : Downloaded;
    }

    public void OpenPage(Uri page) => Pages.Add(page);
}

public sealed class SnesViewModelTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-snesvm-" + Guid.NewGuid().ToString("N"));
    private readonly FakeAppsBackend _apps = new();
    private readonly FakeSnesBackend _snes = new();
    private readonly FakeDialogs _dialogs = new();

    private static SnesRomInfo Rom(string name, long bytes = 512 * 1024, string? problem = null) =>
        new(Path.Combine(@"C:\roms", name), name, bytes, "JOGO", 0x1234u, false, null, problem);

    private static SnesInstalled OnStick(string title, string rom = "Jogo.sfc") =>
        new(title, Path.Combine(Root, "APPS", "SNES - " + title), "SN_JOGO.ELF", Path.Combine(Root, "SNES", rom), null, 512 * 1024);

    private async Task<AppsViewModel> OpenAsync(long free = 1L << 30, ISnesBackend? snes = null, IReadOnlyList<StickApp>? apps = null)
    {
        _apps.Snapshot = new AppsSnapshot(apps ?? [], [], null);
        var vm = new AppsViewModel(_apps, _dialogs, () => false, snes: snes ?? _snes);
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.ExFat, free));
        await vm.OpenedAsync();
        return vm;
    }

    [Fact]
    public void The_switch_is_on_in_debug_off_in_release_and_has_its_own_option()
    {
#if DEBUG
        Assert.True(PendingFeatures.Current.SuperNintendo);
#else
        Assert.False(PendingFeatures.Current.SuperNintendo);
#endif
        var hidden = new PendingFeatures(false);
        Assert.Equal("--super-nintendo", PendingFeatures.SuperNintendoSwitch);
        Assert.False(PendingFeatures.For([], hidden).SuperNintendo);
        Assert.False(PendingFeatures.For(["--biblioteca-de-rede", "--hd-interno"], hidden).SuperNintendo);
        Assert.True(PendingFeatures.For(["--SUPER-NINTENDO"], hidden).SuperNintendo);
        Assert.False(PendingFeatures.For(["--super-nintendo"], hidden).NetworkLibrary);
    }

    [Fact]
    public void Hidden_the_tab_has_no_section() => OneThread.Run(async () =>
    {
        var vm = new AppsViewModel(_apps, _dialogs, () => false);
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.ExFat, 1L << 30));
        await vm.OpenedAsync();
        Assert.Null(vm.Snes);
    });

    [Fact]
    public void Subfolders_are_read_by_default_and_unticking_reads_only_the_folder_again() => OneThread.Run(async () =>
    {
        // The owner's games sit in folders by region inside the chosen one (18/12/2026).
        _snes.Roms = [Rom("Chrono Trigger (USA).sfc")];
        _dialogs.Folders.Enqueue(@"C:\roms");
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        Assert.True(snes.Subfolders);

        await snes.ChooseFolderCommand.ExecuteAsync(null);
        Assert.Equal((@"C:\roms", true), _snes.Scans[^1]);

        snes.Subfolders = false;
        for (var i = 0; i < 200 && (_snes.Scans.Count < 2 || snes.IsScanning); i++) await Task.Delay(10);
        Assert.Equal((@"C:\roms", false), _snes.Scans[^1]);
        Assert.Equal([false], _snes.SavedSubfolders);
    });

    private static PS2Kit.Core.Redump.RedumpList NoIntro() => PS2Kit.Core.Redump.RedumpList.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""
        clrmamepro ( name "Nintendo - Super Nintendo Entertainment System" version "2026.11.14" )
        game ( name "Original (USA)" rom ( name "Original (USA).sfc" size 524288 crc 00001234 md5 0123456789abcdef0123456789abcdef ) )
        """)), PS2Kit.Core.Redump.RomListKind.Snes);

    [Fact]
    public void Conferir_com_a_lista_downloads_it_on_yes_and_marks_each_rom() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Original (USA).sfc"), new SnesRomInfo(@"C:\roms\Traduzido.sfc", "Traduzido.sfc", 512 * 1024, "JOGO", 0x9999u, false, null, null)];
        _snes.DownloadedRomList = NoIntro();
        _dialogs.Folders.Enqueue(@"C:\roms");
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        await snes.ChooseFolderCommand.ExecuteAsync(null);
        Assert.All(snes.Roms, r => Assert.Null(r.ListVerdict));   // no list yet: nothing is said

        _dialogs.Answers.Enqueue(true);
        await snes.CheckListCommand.ExecuteAsync(null);

        Assert.Equal(1, _snes.RomListDownloads);
        Assert.Contains("No-Intro", _dialogs.Questions[^1]);
        Assert.Equal("igual ao cartucho original", snes.Roms[0].StateText);
        Assert.Equal("diferente do original", snes.Roms[1].StateText);
        Assert.StartsWith("Das 2 ROMs, 1 são iguais", snes.ListNotice);
    });

    [Fact]
    public void A_kept_list_marks_the_roms_as_soon_as_the_folder_is_read() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Original (USA).sfc")];
        _snes.RomList = NoIntro();
        _dialogs.Folders.Enqueue(@"C:\roms");
        var vm = await OpenAsync();
        await vm.Snes!.ChooseFolderCommand.ExecuteAsync(null);

        Assert.Equal(PS2Kit.Core.Redump.RedumpVerdict.Known, vm.Snes.Roms[0].ListVerdict);
        Assert.Equal(0, _snes.RomListDownloads);
    });

    [Fact]
    public void A_failed_download_tells_what_to_do() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Original (USA).sfc")];
        _dialogs.Folders.Enqueue(@"C:\roms");
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        await snes.ChooseFolderCommand.ExecuteAsync(null);

        _dialogs.Answers.Enqueue(true);
        await snes.CheckListCommand.ExecuteAsync(null);

        Assert.Contains("Confira a internet", snes.ListNotice);
        Assert.Null(snes.Roms[0].ListVerdict);
    });

    [Fact]
    public void Choosing_the_folder_lists_the_roms_and_keeps_the_folder() => OneThread.Run(async () =>
    {
        _snes.Roms = [Rom("Chrono Trigger (USA).sfc"), Rom("grande.bin", problem: "Grande demais.")];
        _dialogs.Folders.Enqueue(@"C:\roms");
        var vm = await OpenAsync();
        var snes = vm.Snes!;

        await snes.ChooseFolderCommand.ExecuteAsync(null);

        Assert.Equal([@"C:\roms"], _snes.SavedFolders);
        Assert.Equal(2, snes.Roms.Count);
        Assert.Equal("Chrono Trigger", snes.Roms[0].Title);
        Assert.True(snes.Roms[0].Selected);
        Assert.False(snes.Roms[1].Selected);
        Assert.False(snes.Roms[1].CanSelect);
        Assert.Equal("Grande demais.", snes.Roms[1].StateText);
        Assert.Throws<InvalidOperationException>(() => snes.Roms[1].Selected = true);
    });

    [Fact]
    public void When_the_second_game_stops_the_first_still_gets_its_cover() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("Um.sfc"), Rom("Dois.sfc")];
        (_snes.WriteError, _snes.WrittenBeforeError) = (new IOException("cheio"), 1);
        var snes = (await OpenAsync()).Snes!;
        foreach (var row in snes.Roms) row.CoverPath = @"C:\" + Path.ChangeExtension(row.Rom.FileName, ".png");

        await snes.WriteCommand.ExecuteAsync(null);

        Assert.Equal(("SN_JOGO0.ELF", @"C:\Um.png"), (Assert.Single(_snes.Covers).Elf, _snes.Covers[0].Image));
        Assert.Null(snes.Roms[0].CoverPath);
        Assert.Equal(@"C:\Dois.png", snes.Roms[1].CoverPath);
        Assert.True(snes.Roms[1].Selected);
    });

    [Fact]
    public void The_simple_mode_offers_no_name_and_no_cover_and_says_why() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("Um.sfc")];
        var snes = (await OpenAsync()).Snes!;
        snes.SelectedRom = snes.Roms[0];
        Assert.True(snes.CoverCommand.CanExecute(null));
        snes.SimpleMode = true;
        Assert.False(snes.CoverCommand.CanExecute(null));
        Assert.False(snes.RenameCommand.CanExecute(null));
        Assert.True(snes.PatchCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_SnesSimpleMode, snes.ItemDisabledReason);
    });

    /// <summary>Found by opening the program: with no stick the kept folder was never read, and the screen said it had no ROM.</summary>
    [Fact]
    public void The_kept_folder_is_read_without_a_stick_and_the_screen_says_it_is_reading() => OneThread.Run(async () =>
    {
        using var gate = new ManualResetEventSlim();
        _snes.Folder = @"C:\roms";
        _snes.SlowFolders[@"C:\roms"] = (gate, [Rom("Jogo.sfc")]);
        var vm = new AppsViewModel(_apps, _dialogs, () => false, snes: _snes);

        var opening = vm.OpenedAsync();
        Assert.Equal(Strings.Snes_Scanning, vm.Snes!.EmptyText);
        gate.Set();
        await opening;

        Assert.Single(vm.Snes.Roms);
        Assert.Equal("", vm.Snes.EmptyText);
    });

    [Fact]
    public void A_folder_chosen_while_another_is_read_is_the_one_that_counts() => OneThread.Run(async () =>
    {
        using var gate = new ManualResetEventSlim();
        _snes.Folder = @"C:\lenta";
        _snes.SlowFolders[@"C:\lenta"] = (gate, [Rom("Velho.sfc"), Rom("Velho 2.sfc")]);
        _snes.Roms = [Rom("Novo.sfc")];
        _dialogs.Folders.Enqueue(@"C:\nova");
        var vm = new AppsViewModel(_apps, _dialogs, () => false, snes: _snes);

        var opening = vm.OpenedAsync();
        await vm.Snes!.ChooseFolderCommand.ExecuteAsync(null);
        gate.Set();
        await opening;

        Assert.Equal("Novo.sfc", Assert.Single(vm.Snes.Roms).Rom.FileName);
    });

    [Fact]
    public void A_cover_chosen_for_a_game_stays_when_the_writing_fails() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("Jogo.sfc")];
        _snes.WriteError = new IOException("cheio");
        var vm = await OpenAsync();
        vm.Snes!.Roms[0].CoverPath = @"C:\capa.png";
        await vm.Snes.WriteCommand.ExecuteAsync(null);
        Assert.Equal(@"C:\capa.png", vm.Snes.Roms[0].CoverPath);
    });

    [Fact]
    public void What_is_on_the_stick_comes_unticked_and_a_written_game_is_unticked() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("Jogo.sfc"), Rom("Outro.sfc")];
        _snes.Stick = [OnStick("Jogo")];
        var snes = (await OpenAsync()).Snes!;
        Assert.Equal([false, true], snes.Roms.Select(r => r.Selected));

        _dialogs.Images.Enqueue(@"C:\capa.png");
        snes.SelectedRom = snes.Roms[0];
        snes.CoverCommand.Execute(null);
        Assert.True(snes.Roms[0].Selected);   // a new cover only goes with the game

        await snes.WriteCommand.ExecuteAsync(null);
        Assert.All(snes.Roms, r => Assert.False(r.Selected));
    });

    [Fact]
    public void Writing_sends_the_chosen_games_with_their_names_and_covers() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc"), Rom("b.sfc")];
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.Roms[0].Title = "Meu Jogo";
        snes.Roms[0].CoverPath = @"C:\capas\a.png";
        snes.Roms[1].Selected = false;
        var gate = new TaskCompletionSource();
        _snes.WriteGate = gate;

        var write = snes.WriteCommand.ExecuteAsync(null);
        // While it writes, the tab is busy and every other tab is locked through it.
        Assert.True(vm.IsWriting);
        Assert.False(snes.WriteCommand.CanExecute(null));
        Assert.False(vm.InstallLocalCommand.CanExecute(null));
        gate.SetResult();
        await write;

        var (root, games) = Assert.Single(_snes.Writes);
        Assert.Equal(Root, root);
        Assert.Equal("Meu Jogo", Assert.Single(games).Title);
        Assert.Equal((Root, "SN_JOGO0.ELF", @"C:\capas\a.png"), Assert.Single(_snes.Covers));
        Assert.Contains("1 jogo(s) gravado(s)", vm.Status);
        Assert.False(vm.IsError);
    });

    [Fact]
    public void Without_room_nothing_is_written_and_it_says_how_much() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc", 4L * 1024 * 1024)];
        var vm = await OpenAsync(free: 1024 * 1024);

        await vm.Snes!.WriteCommand.ExecuteAsync(null);

        Assert.Empty(_snes.Writes);
        Assert.True(vm.IsError);
        Assert.Contains("Não cabe", vm.Status);
    });

    [Fact]
    public void The_simple_mode_writes_only_the_roms_and_the_emulator_when_missing() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc")];
        var vm = await OpenAsync();
        vm.Snes!.SimpleMode = true;

        await vm.Snes.WriteCommand.ExecuteAsync(null);

        Assert.Empty(_snes.Writes);
        Assert.True(Assert.Single(_snes.SimpleWrites).WithEmulator);
    });

    [Fact]
    public void An_old_opl_shows_the_notice() => OneThread.Run(async () =>
    {
        var vm = await OpenAsync(apps: [new StickApp("Open PS2 Loader", Path.Combine(Root, "APPS", "OPL"), "OPNPS2LD.ELF", AppState.UpdateAvailable, "opl",
            "1.1.0", null, null, null)]);
        Assert.Equal(OplArgv.UnknownText, vm.Snes!.OplNotice);

        var ready = await OpenAsync(apps: [new StickApp("Open PS2 Loader", Path.Combine(Root, "APPS", "OPL"), "OPNPS2LD.ELF", AppState.UpToDate, "opl",
            "1.2", null, null, null)]);
        Assert.Null(ready.Snes!.OplNotice);
    });

    [Fact]
    public void Removing_asks_first_and_cancel_keeps_the_game() => OneThread.Run(async () =>
    {
        _snes.Stick = [OnStick("Jogo")];
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedStickGame = Assert.Single(snes.OnStick);

        _dialogs.DangerAnswers.Enqueue(false);
        await snes.RemoveCommand.ExecuteAsync(null);
        Assert.Empty(_snes.Removes);
        Assert.Contains("O save é copiado para o computador antes", Assert.Single(_dialogs.DangerQuestions));

        _dialogs.DangerAnswers.Enqueue(true);
        snes.SelectedStickGame = Assert.Single(snes.OnStick);
        await snes.RemoveCommand.ExecuteAsync(null);
        Assert.Equal("Jogo", Assert.Single(_snes.Removes).Title);
    });

    [Fact]
    public void A_patch_for_another_version_is_refused_with_the_reason() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc")];
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.SelectedRom = snes.Roms[0];
        var before = snes.Roms[0].Title;

        _snes.PatchResult = new PatchCheck(false, RomPatch.OtherVersionText);
        _dialogs.Files.Enqueue(@"C:\trad\outra.bps");
        snes.PatchCommand.Execute(null);
        Assert.Null(snes.Roms[0].PatchPath);
        Assert.True(vm.IsError);
        Assert.Equal(RomPatch.OtherVersionText, vm.Status);

        _snes.PatchResult = new PatchCheck(true, null);
        _dialogs.Files.Enqueue(@"C:\trad\certa.ips");
        snes.PatchCommand.Execute(null);
        Assert.Equal(@"C:\trad\certa.ips", snes.Roms[0].PatchPath);
        Assert.Equal(before + " (traduzido)", snes.Roms[0].Title);
        Assert.Empty(_snes.Writes);   // only a choice: nothing written yet
    });

    [Fact]
    public void The_emulator_settings_are_read_and_written() => OneThread.Run(async () =>
    {
        var config = Snes9xConfig.Read("");
        config.VideoMode = 2;
        _snes.Config = config;
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        Assert.Equal(2, snes.VideoMode);
        Assert.Equal(0, snes.FrameskipIndex);   // automatic

        snes.FrameskipIndex = 3;
        await snes.SaveConfigCommand.ExecuteAsync(null);

        Assert.Equal(2, Assert.Single(_snes.Configs).Frameskip);
    });

    [Fact]
    public void Without_a_stick_nothing_can_be_written() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc")];
        var vm = new AppsViewModel(_apps, _dialogs, () => false, snes: _snes);
        await vm.OpenedAsync();
        Assert.False(vm.Snes!.WriteCommand.CanExecute(null));
        Assert.Equal("Escolha um pendrive primeiro.", vm.Snes.WriteDisabledReason);
    });

    [Fact]
    public void The_section_shows_only_with_the_switch() => Ui.Run(async () =>
    {
        var hidden = new AppsView { DataContext = new AppsViewModel(new FakeAppsBackend(), new FakeDialogs(), () => false) };
        Ui.Host(hidden);
        await Ui.Settle();
        Assert.DoesNotContain(Ui.All<Button>(hidden), b => b.IsVisible && Equals(b.Content, "Gravar no pendrive"));
        Assert.DoesNotContain(Ui.All<TextBlock>(hidden), t => t.IsVisible && t.Text == "Super Nintendo");

        var shown = await OpenAsync();
        var view = new AppsView { DataContext = shown };
        Ui.Host(view);
        await Ui.Settle();
        Assert.Contains(Ui.All<Button>(view), b => b.IsVisible && Equals(b.Content, "Gravar no pendrive"));
        Assert.Contains(Ui.All<TextBlock>(view), t => t.IsVisible && t.Text == "Super Nintendo");
    });
    // ---- automatic covers (stage 17, part 3)

    [Fact]
    public void The_chosen_image_wins_and_only_the_others_look_for_a_cover() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc"), new SnesRomInfo(@"C:\roms\b.zip", "b.zip", 512 * 1024, "TITULO B", 0x1u, false, "Jogo B (USA).sfc", null)];
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        snes.Roms[0].CoverPath = @"C:\capas\a.png";
        snes.Roms[1].Title = "Jogo B" + Strings.Snes_TranslatedSuffix;

        await snes.WriteCommand.ExecuteAsync(null);

        Assert.Equal((Root, "SN_JOGO0.ELF", @"C:\capas\a.png"), Assert.Single(_snes.Covers));
        var asked = Assert.Single(Assert.Single(_snes.AutoCoverCalls));
        Assert.Equal(new SnesCoverRequest("SN_JOGO1.ELF", "Jogo B (USA).sfc", "Jogo B", "TITULO B"), asked);
    });

    /// <summary>
    /// The tab reads the ROMs of the PC and the stick side by side. In the window both end on the one UI thread; here
    /// they must too, or one fills the list while the other walks it (it failed about 1 time in 5 of the whole suite).
    /// </summary>
    [Fact]
    public void Opening_the_tab_many_times_never_trips_over_the_two_readings() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = Enumerable.Range(0, 40).Select(i => Rom($"r{i}.sfc")).ToArray();

        for (var i = 0; i < 150; i++)
        {
            var vm = await OpenAsync();
            Assert.Equal(40, vm.Snes!.Roms.Count);
        }
    });

    [Fact]
    public void The_result_says_how_many_covers_went_in_and_how_to_try_again() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc"), Rom("b.sfc"), Rom("c.sfc")];
        _snes.AutoCoverAnswer = games => new SnesCoverReport(1, 1, 1);
        var vm = await OpenAsync();

        await vm.Snes!.WriteCommand.ExecuteAsync(null);

        Assert.Contains("3 jogo(s) gravado(s)", vm.Status);
        Assert.Contains(string.Format(Format.Culture, Strings.Snes_AutoCovers, 1), vm.Status);
        Assert.Contains(string.Format(Format.Culture, Strings.Snes_AutoCoversNotFound, 1), vm.Status);
        Assert.Contains(string.Format(Format.Culture, Strings.Snes_AutoCoversRetry, 1), vm.Status);
        Assert.Contains("libretro-thumbnails", Strings.Snes_AutoCovers);
        Assert.False(vm.IsError);
    });

    [Fact]
    public void A_cover_that_fails_never_undoes_the_written_game() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc")];
        _snes.AutoCoverError = new System.Net.Http.HttpRequestException("sem internet");
        var vm = await OpenAsync();
        var snes = vm.Snes!;

        await snes.WriteCommand.ExecuteAsync(null);

        Assert.Single(_snes.Writes);
        Assert.Contains("1 jogo(s) gravado(s)", vm.Status);
        Assert.Contains(string.Format(Format.Culture, Strings.Snes_AutoCoversRetry, 1), vm.Status);
        Assert.False(vm.IsError);
        Assert.False(snes.Roms[0].Selected);   // written: not written again on the next click
    });

    [Fact]
    public void The_simple_mode_looks_for_no_cover() => OneThread.Run(async () =>
    {
        _snes.Folder = @"C:\roms";
        _snes.Roms = [Rom("a.sfc")];
        var snes = (await OpenAsync()).Snes!;
        snes.SimpleMode = true;

        await snes.WriteCommand.ExecuteAsync(null);

        Assert.Single(_snes.SimpleWrites);
        Assert.Empty(_snes.AutoCoverCalls);
    });

    [Fact]
    public void Download_missing_covers_asks_only_the_games_without_a_cover_with_the_rom_of_the_stick() => OneThread.Run(async () =>
    {
        var with = OnStick("Com capa", "Com_capa.sfc") with { HasCover = true, ElfName = "SN_COM.ELF" };
        var without = OnStick("Sem capa", "Sem_capa.sfc") with { ElfName = "SN_SEM.ELF" };
        _snes.Stick = [with, without];
        _snes.AutoCoverAnswer = games => new SnesCoverReport(games.Count, 0, 0);
        var vm = await OpenAsync();
        var snes = vm.Snes!;
        Assert.True(snes.DownloadCoversCommand.CanExecute(null));
        Assert.Equal("", snes.CoversDisabledReason);

        await snes.DownloadCoversCommand.ExecuteAsync(null);

        var asked = Assert.Single(Assert.Single(_snes.AutoCoverCalls));
        Assert.Equal(new SnesCoverRequest("SN_SEM.ELF", "Sem_capa.sfc", "Sem capa", null, without.RomPath), asked);
        Assert.Contains(string.Format(Format.Culture, Strings.Snes_AutoCovers, 1), vm.Status);
        Assert.DoesNotContain(string.Format(Format.Culture, Strings.Snes_AutoCoversNotFound, 0), vm.Status);
    });

    [Fact]
    public void Download_missing_covers_is_off_when_every_game_has_one_and_says_why() => OneThread.Run(async () =>
    {
        _snes.Stick = [OnStick("Com capa") with { HasCover = true }];
        var snes = (await OpenAsync()).Snes!;

        Assert.False(snes.DownloadCoversCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_SnesNoMissingCover, snes.CoversDisabledReason);
    });

    [Fact]
    public void Download_missing_covers_without_internet_says_to_try_again() => OneThread.Run(async () =>
    {
        _snes.Stick = [OnStick("Sem capa")];
        _snes.AutoCoverAnswer = games => new SnesCoverReport(0, 0, games.Count);
        var vm = await OpenAsync();

        await vm.Snes!.DownloadCoversCommand.ExecuteAsync(null);

        Assert.Equal(string.Format(Format.Culture, Strings.Snes_AutoCoversRetry, 1), vm.Status);
    });
}
