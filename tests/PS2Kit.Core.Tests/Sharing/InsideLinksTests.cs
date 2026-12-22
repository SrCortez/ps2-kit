using System.Runtime.Versioning;
using System.Security.Cryptography;
using PS2Kit.Core.Art;
using PS2Kit.Core.Check;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Net;
using PS2Kit.Core.Sharing;
using PS2Kit.Core.Tests.Themes;
using static PS2Kit.Core.Tests.Sharing.RecycledFilesTests;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>
/// A link (junction) made inside the network library must never let the program reach the folder it points to. Real
/// junctions, only inside the test's own temporary folder; a fake Recycle Bin. The walk of the library is blinded here
/// (<see cref="TempFacts.BlindInside"/>), as when a link appears after it: what stops each act is the check of its own
/// paths (<see cref="NetworkLibrary.RequireInside"/>) through the one door, <see cref="ITargetFiles"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class InsideLinksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-insidelinks-" + Guid.NewGuid().ToString("N"));
    private readonly string _games;
    private readonly string _lib;
    private readonly string _outside;
    private readonly TempFacts _facts = new() { BlindInside = true };
    private readonly FakeBin _bin;
    private readonly NetworkFolder _library;
    private static readonly GameCode Code = new("SLUS_215.03");

    public InsideLinksTests()
    {
        _games = Directory.CreateDirectory(Path.Combine(_dir, "Acervo PS2")).FullName;
        _lib = Directory.CreateDirectory(Path.Combine(_dir, "PS2Rede")).FullName;
        _outside = Directory.CreateDirectory(Path.Combine(_dir, "Fora")).FullName;
        foreach (var name in new[]
                 {
                     "Jogo.iso", "Jogo.iso.part", "SLUS_215.03_COV.png", "SLUS_215.03_COV.png.part", "SLUS_215.03.cfg",
                     "SLUS_215.03.cfg.part", "SLUS_215.03.cht", "SLUS_215.03.cht.part", "Cartao.bin", "Cartao.bin.part",
                 })
            File.WriteAllBytes(Path.Combine(_outside, name), [.. System.Text.Encoding.UTF8.GetBytes(name)]);
        Directory.CreateDirectory(Path.Combine(_outside, "pasta"));
        File.WriteAllText(Path.Combine(_outside, "pasta", "a.txt"), "a");
        _bin = new FakeBin(Path.Combine(_dir, "Lixeira"));
        _library = new NetworkLibrary(_facts).Accept(_lib, Limits());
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

    private RecycledFiles Files() => new(new NetworkLibrary(_facts), _library, Limits, _bin, () => [_games]);

    /// <summary>
    /// Names, sizes, dates and a hash of the bytes of every file in the outside folder, and the names of its folders (the
    /// date of a folder is left out: Windows updates it late, after a file inside is made).
    /// </summary>
    private List<string> Snapshot() =>
        [.. new DirectoryInfo(_outside).EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
            .OrderBy(f => f.FullName, StringComparer.Ordinal)
            .Select(f => f is FileInfo file
                ? $"{Path.GetRelativePath(_outside, file.FullName)}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.FullName)))}"
                : $"{Path.GetRelativePath(_outside, f.FullName)}\\")];

    /// <summary>Makes <paramref name="where"/> (inside the library) a junction to the outside folder.</summary>
    private string LinkAt(string where)
    {
        var at = Path.Combine(_lib, where);
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        Junction.Create(at, _outside);
        return at;
    }

    public static TheoryData<string> Places => new() { "DVD", "CD", "ART", "CFG", "CHT", "VMC", @"DVD\sub" };

    [Theory]
    [MemberData(nameof(Places))]
    public void Every_act_of_the_door_is_refused_through_a_link(string where)
    {
        var at = LinkAt(where);
        var before = Snapshot();
        var files = Files();
        var acts = new Action[]
        {
            () => files.NewFile(Path.Combine(at, "novo.iso.part")),
            () => files.CreateFolder(Path.Combine(at, "nova")),
            () => files.Move(Path.Combine(at, "Jogo.iso"), Path.Combine(at, "Outro.iso")),
            () => files.Move(Path.Combine(at, "Jogo.iso"), Path.Combine(_lib, "Jogo.iso")),
            () => files.MoveFolder(Path.Combine(at, "pasta"), Path.Combine(at, "pasta2")),
            () => files.DeletePart(Path.Combine(at, "Jogo.iso.part")),
            () => files.Delete(Path.Combine(at, "Jogo.iso")),
            () => files.Replace(Path.Combine(at, "SLUS_215.03.cfg.part"), Path.Combine(at, "SLUS_215.03.cfg")),
        };
        foreach (var act in acts) Assert.Throws<NetworkLibraryException>(act);
        Assert.Equal(before, Snapshot());
        Assert.Empty(_bin.Sent);
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task Every_write_of_the_core_stops_at_a_link(string where)
    {
        var at = LinkAt(where);
        var before = Snapshot();
        var game = new InstalledGame(Code, "Jogo", where.StartsWith("CD", StringComparison.Ordinal) ? GameStorage.IsoCd : GameStorage.IsoDvd,
            Path.Combine(at, "Jogo.iso"), 8, []);
        var vmcs = new VmcStore(_ => 1);
        var config = new GameConfigStore(vmcs) { FilesFor = _ => Files() };
        var installer = new ArtInstaller(new NoNetwork(), Path.Combine(_dir, "cache")) { FilesFor = _ => Files() };
        var image = Path.Combine(_dir, "capa.png");
        File.WriteAllBytes(image, [1, 2, 3]);

        Try(() => StickGameEdits.Rename(_lib, game, "Outro", Files()));
        Try(() => StickGameEdits.RenameIso(Path.Combine(at, "Jogo.iso"), "Outro.iso", Files()));
        Try(() => StickGameEdits.Delete(_lib, StickGameEdits.PlanDelete(_lib, game, [game]), Files()));
        Try(() => DriveCheckFixer.Apply(_lib, new CheckFix(FixKind.MoveFile, Path.Combine(at, "Jogo.iso"), Path.Combine(at, "Novo.iso"), "x"), Files()));
        Try(() => DriveCheckFixer.Apply(_lib, new CheckFix(FixKind.MoveFolder, Path.Combine(at, "pasta"), Path.Combine(at, "pasta2"), "x"), Files()));
        Try(() => DriveCheckFixer.Apply(_lib, new CheckFix(FixKind.CreateFolder, null, Path.Combine(at, "nova"), "x"), Files()));
        Try(() => GameCopier.CleanupPartials(_lib, Files()));
        Try(() => DriveScanner.ScanWithCleanup(_lib, Files()));
        Try(() => OplLayout.EnsureFolders(_lib, Files()));
        Try(() => config.Save(_lib, Code, new GameSettings { CompatModes = 1 }));
        Try(() => config.SaveCheats(_lib, Code, "Jogo", [new Cheat("Vida", ["10000000 00000001"])]));
        Try(() => config.Remove(_lib, Code));
        await TryAsync(() => vmcs.CreateAsync(_lib, "Cartao", 8, CancellationToken.None, Files()));
        await TryAsync(() => installer.InstallLocalAsync(Code, _lib, ArtType.COV, image));
        Try(() => ArtInstaller.DeleteArt(_lib, Code.Value, null, Files()));

        Assert.Equal(before, Snapshot());
        // What went to the Recycle Bin is the library's own (a CFG made and removed above), never a file through the link.
        Assert.DoesNotContain(_bin.Sent, p => p.StartsWith(at + "\\", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Without_the_blind_the_rule_itself_refuses_a_link_anywhere_inside_and_names_it()
    {
        var at = LinkAt(@"DVD\sub");
        var rule = new NetworkLibrary(new TempFacts());
        var e = Assert.Throws<NetworkLibraryException>(() => rule.Require(_library, Limits()));
        Assert.Equal(string.Format(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), NetworkLibrary.LinkInsideText, at), e.Message);
        Assert.Equal(e.Message, rule.WhyNot(_lib, Limits()));
    }

    private static void Try(Action act)
    {
        try { act(); }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException) { }
    }

    private static async Task TryAsync(Func<Task> act)
    {
        try { await act(); }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException) { }
    }

    private sealed class NoNetwork : IHttpSource
    {
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) => throw new HttpRequestException("sem rede nos testes");
        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new HttpRequestException("sem rede nos testes");
    }
}
