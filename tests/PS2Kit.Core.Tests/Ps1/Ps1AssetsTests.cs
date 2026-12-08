using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Net;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Tests.Fakes;

namespace PS2Kit.Core.Tests.Ps1;

public sealed class Ps1AssetsTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_tmp)) Directory.Delete(_tmp, recursive: true);
    }

    private static readonly string[] Names = ["POPSTARTER.ELF", "POPS_IOX.PAK", "usbd.irx", "usbhdfsd.irx"];

    private static byte[] BodyOf(string name) => Encoding.ASCII.GetBytes("fake body of " + name);

    private static string Url(string name) => "https://example.test/" + name;

    private static Ps1AssetConfig Config() => new(Names.Select(n =>
    {
        var body = BodyOf(n);
        return new Ps1Asset(n, Url(n), Convert.ToHexString(SHA256.HashData(body)), body.Length);
    }).ToList());

    private static FakeHttpSource Server()
    {
        var http = new FakeHttpSource();
        foreach (var n in Names) http.Respond(Url(n), 200, BodyOf(n));
        return http;
    }

    private string Folder => Path.Combine(_tmp, "ps1");

    [Fact]
    public async Task DownloadsAndChecks()
    {
        var http = Server();
        var set = await new Ps1AssetStore(http, Folder, Config()).EnsureAsync(CancellationToken.None);

        Assert.Equal(Path.Combine(Folder, "POPSTARTER.ELF"), set.PopStarter);
        Assert.Equal(Path.Combine(Folder, "POPS_IOX.PAK"), set.PopsIox);
        Assert.Equal(Path.Combine(Folder, "usbd.irx"), set.UsbdIrx);
        Assert.Equal(Path.Combine(Folder, "usbhdfsd.irx"), set.UsbhdfsdIrx);
        foreach (var n in Names) Assert.Equal(BodyOf(n), File.ReadAllBytes(Path.Combine(Folder, n)));
        Assert.Equal(4, http.GetCalls);
        Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
    }

    [Fact]
    public async Task WrongChecksumRefusedAndNoFileLeft()
    {
        var http = Server().Respond(Url("usbd.irx"), 200, "tampered");
        var ex = await Assert.ThrowsAsync<Ps1AssetException>(() =>
            new Ps1AssetStore(http, Folder, Config()).EnsureAsync(CancellationToken.None));

        Assert.Contains("usbd.irx", ex.Message);
        Assert.Contains("foi descartado", ex.Message);
        Assert.DoesNotContain("tente de novo", ex.Message, StringComparison.OrdinalIgnoreCase);   // the job says how to try again
        // The checksum is fixed in the program: waiting never fixes it, a newer PS2 Kit does.
        Assert.DoesNotContain("minutos", ex.Message);
        Assert.EndsWith("a fonte mudou o arquivo: procure uma versão mais nova do PS2 Kit.", ex.Message);
        Assert.False(File.Exists(Path.Combine(Folder, "usbd.irx")));
        Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
    }

    [Fact]
    public async Task FileLargerThanTheListSaysIsRefusedTheSameWay()
    {
        var http = Server().Respond(Url("usbd.irx"), 200, new byte[BodyOf("usbd.irx").Length + 1]);
        var ex = await Assert.ThrowsAsync<Ps1AssetException>(() =>
            new Ps1AssetStore(http, Folder, Config()).EnsureAsync(CancellationToken.None));

        Assert.Contains("usbd.irx", ex.Message);
        Assert.Contains("não é o esperado e foi descartado", ex.Message);
        Assert.False(File.Exists(Path.Combine(Folder, "usbd.irx")));
    }

    [Fact]
    public async Task OfflineGivesClearMessage()
    {
        var ex = await Assert.ThrowsAsync<Ps1AssetException>(() =>
            new Ps1AssetStore(FakeHttpSource.Offline(), Folder, Config()).EnsureAsync(CancellationToken.None));

        Assert.Contains("Confira a internet", ex.Message);
        Assert.Contains("POPSTARTER.ELF", ex.Message);
        Assert.DoesNotContain("tente de novo", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ServerErrorGivesClearMessage()
    {
        var http = Server().Respond(Url("POPS_IOX.PAK"), 404);
        var ex = await Assert.ThrowsAsync<Ps1AssetException>(() =>
            new Ps1AssetStore(http, Folder, Config()).EnsureAsync(CancellationToken.None));

        Assert.Contains("Não consegui baixar POPS_IOX.PAK", ex.Message);
    }

    [Fact]
    public async Task AlreadyStoredNotDownloadedAgain()
    {
        var http = Server();
        var store = new Ps1AssetStore(http, Folder, Config());
        await store.EnsureAsync(CancellationToken.None);
        var before = http.GetCalls;

        await store.EnsureAsync(CancellationToken.None);

        Assert.Equal(before, http.GetCalls);
        var offline = FakeHttpSource.Offline();
        await new Ps1AssetStore(offline, Folder, Config()).EnsureAsync(CancellationToken.None);
        Assert.Equal(0, offline.GetCalls);
    }

    [Fact]
    public async Task CorruptStoredFileRedownloaded()
    {
        var http = Server();
        var store = new Ps1AssetStore(http, Folder, Config());
        await store.EnsureAsync(CancellationToken.None);
        File.WriteAllText(Path.Combine(Folder, "usbhdfsd.irx"), "corrupt");
        var before = http.GetCalls;

        await store.EnsureAsync(CancellationToken.None);

        Assert.Equal(before + 1, http.GetCalls);
        Assert.Equal(BodyOf("usbhdfsd.irx"), File.ReadAllBytes(Path.Combine(Folder, "usbhdfsd.irx")));
    }

    [Fact]
    public async Task CorruptStoredFileRemovedWhenRedownloadFails()
    {
        await new Ps1AssetStore(Server(), Folder, Config()).EnsureAsync(CancellationToken.None);
        File.WriteAllText(Path.Combine(Folder, "usbd.irx"), "corrupt");

        await Assert.ThrowsAsync<Ps1AssetException>(() =>
            new Ps1AssetStore(FakeHttpSource.Offline(), Folder, Config()).EnsureAsync(CancellationToken.None));

        Assert.False(File.Exists(Path.Combine(Folder, "usbd.irx")));
    }

    [Fact]
    public async Task UserCancellationPropagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Ps1AssetStore(new TimingOutHttp(), Folder, Config()).EnsureAsync(cts.Token));
    }

    [Fact]
    public async Task TimeoutIsDownloadFailure()
    {
        var ex = await Assert.ThrowsAsync<Ps1AssetException>(() =>
            new Ps1AssetStore(new TimingOutHttp(), Folder, Config()).EnsureAsync(CancellationToken.None));
        Assert.Contains("Confira a internet", ex.Message);
    }

    [Fact]
    public void DefaultConfigHasTheFourAssets()
    {
        var a = Ps1AssetConfig.LoadDefault().Assets;

        Assert.Equal(4, a.Count);
        Check(a[0], "POPSTARTER.ELF", 167700, "734C813E8E8EC2C6729EC5E15DD46AB696E90DEEADE8D0B2CA3AD03782781AA1",
            "https://raw.githubusercontent.com/ConzZah/POPSicle/main/POPSTARTER.ELF");
        Check(a[1], "POPS_IOX.PAK", 938168, "9FA120429A73B632029B4F0FD554CD45C1E770F8EC020ECC3120B38A2B983E6E",
            "https://raw.githubusercontent.com/AnimMouse/POPS-binaries/main/POPS_IOX.PAK");
        Check(a[2], "usbd.irx", 48500, "5EA4818BA1CF5207F6D7CADB4C13B5AFA88C37C260750C21155B079A8C18F369",
            "https://raw.githubusercontent.com/IceWeedo/PS2BBL-OpenTuna-Update-Pack/HEAD/MC/POPSTARTER/usbd.irx");
        Check(a[3], "usbhdfsd.irx", 34508, "70A369E47745E7F995FA771EDBBFED086727B759FBA915A7070C0FBCF061DD34",
            "https://raw.githubusercontent.com/IceWeedo/PS2BBL-OpenTuna-Update-Pack/HEAD/MC/POPSTARTER/usbhdfsd.irx");
    }

    private static void Check(Ps1Asset a, string name, long size, string sha, string url)
    {
        Assert.Equal(name, a.Name);
        Assert.Equal(size, a.Size);
        Assert.Equal(sha, a.Sha256);
        Assert.Equal(url, a.Url);
    }

    /// <summary>Throws like HttpClient does on a timeout (or on an already cancelled token).</summary>
    private sealed class TimingOutHttp : IHttpSource
    {
        public Task<HttpResult> GetAsync(Uri uri, CancellationToken ct) =>
            throw new TaskCanceledException("timeout (fake)");

        public Task<bool> ExistsAsync(Uri uri, CancellationToken ct) => throw new NotSupportedException();
    }
}
