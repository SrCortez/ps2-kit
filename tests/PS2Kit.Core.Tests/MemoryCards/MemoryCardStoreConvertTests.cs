using System.Security.Cryptography;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>"Trazer do PCSX2…" (a new card on the stick) and "Levar para o PCSX2…" (a file on the computer), in a temp folder.</summary>
public sealed class MemoryCardStoreConvertTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "ps2kit-mcc-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_base, "stick");
    private string Pc => Path.Combine(_base, "pc");
    private Func<string, int> _extents = _ => 1;
    private long _free = long.MaxValue;

    public MemoryCardStoreConvertTests()
    {
        Directory.CreateDirectory(Path.Combine(Root, "VMC"));
        Directory.CreateDirectory(Pc);
    }

    public void Dispose()
    {
        try { Directory.Delete(_base, true); } catch (IOException) { }
    }

    private MemoryCardStore Store() => new(p => _extents(p), _ => _free, () => CardBuilder.Made);

    private static async Task<CardBuilder> Card()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("BASLUS-20312JOGO", [("icon.sys", CardBuilder.Icon("Jogo", "Um")), ("dados", CardBuilder.Data(9000, 3))], CardBuilder.Made);
        return b;
    }

    /// <summary>A PCSX2 file of the card, made by the store's own "Levar" from a card put on the stick for it.</summary>
    private async Task<(string Path, byte[] Opl)> Pcsx2File()
    {
        var opl = (await Card()).Bytes;
        await File.WriteAllBytesAsync(Path.Combine(Root, "VMC", "Origem.bin"), opl);
        var path = Path.Combine(Pc, "Mcd001.ps2");
        await Store().SendAsync(Root, "Origem", path, CancellationToken.None);
        File.Delete(Path.Combine(Root, "VMC", "Origem.bin"));
        return (path, opl);
    }

    private string[] VmcFiles() => Directory.GetFiles(Path.Combine(Root, "VMC")).Select(Path.GetFileName).Order().ToArray()!;

    [Fact]
    public async Task Send_writes_a_card_that_opens_with_the_same_saves()
    {
        var (path, opl) = await Pcsx2File();

        var file = await File.ReadAllBytesAsync(path);
        Assert.Equal(8 * 1024 * 1056, file.Length);
        Assert.Equal(opl, Pcsx2Card.ToOpl(file));
        Assert.Equal(["Mcd001.ps2"], Directory.GetFiles(Pc).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Send_failure_leaves_no_part_and_keeps_an_existing_file()
    {
        var opl = (await Card()).Bytes;
        await File.WriteAllBytesAsync(Path.Combine(Root, "VMC", "Origem.bin"), opl);
        var destination = Path.Combine(Pc, "existe.ps2");
        await File.WriteAllTextAsync(destination, "do usuário");
        await File.WriteAllTextAsync(destination + ".part", "também do usuário");
        File.SetAttributes(destination, FileAttributes.ReadOnly);   // the last step (replacing it) fails
        try
        {
            var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().SendAsync(Root, "Origem", destination, CancellationToken.None));
            Assert.Equal(MemoryCardProblem.PcWriteFailed, e.Problem);
        }
        finally
        {
            File.SetAttributes(destination, FileAttributes.Normal);
        }

        Assert.Equal("do usuário", await File.ReadAllTextAsync(destination));
        Assert.Equal("também do usuário", await File.ReadAllTextAsync(destination + ".part"));
        Assert.Equal(["existe.ps2", "existe.ps2.part"], Directory.GetFiles(Pc).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task Bring_creates_a_card_with_the_same_saves()
    {
        var (path, opl) = await Pcsx2File();

        var entry = await Store().BringAsync(path, Root, "Trazido", CancellationToken.None);

        Assert.Equal(new VmcEntry("Trazido", 8, true, false), entry);
        Assert.Equal(opl, await File.ReadAllBytesAsync(Path.Combine(Root, "VMC", "Trazido.bin")));
        Assert.Equal(["Trazido.bin"], VmcFiles());
        Assert.Equal(["Jogo Um"], Store().Open(Root, "Trazido").Saves.Select(s => s.Title));
    }

    [Fact]
    public async Task Bring_never_overwrites_a_card()
    {
        var (path, _) = await Pcsx2File();
        var mine = Path.Combine(Root, "VMC", "Trazido.bin");
        await File.WriteAllTextAsync(mine, "cartão de alguém");

        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Store().BringAsync(path, Root, "Trazido", CancellationToken.None));

        Assert.Equal(VmcStore.ExistsText, e.Message);
        Assert.Equal("cartão de alguém", await File.ReadAllTextAsync(mine));
        Assert.Equal(["Trazido.bin"], VmcFiles());
    }

    [Theory]
    [InlineData("")]
    [InlineData("ação")]
    [InlineData("a/b")]
    [InlineData("12345678901234567890123456789012")]
    public async Task Bring_refuses_a_bad_name(string name)
    {
        var (path, _) = await Pcsx2File();
        var e = await Assert.ThrowsAsync<ArgumentException>(() => Store().BringAsync(path, Root, name, CancellationToken.None));
        Assert.Equal(VmcStore.NameProblem(name), e.Message.Split(" (Parameter")[0]);
        Assert.Empty(VmcFiles());
    }

    [Fact]
    public async Task Bring_refuses_a_fragmented_result_and_leaves_nothing()
    {
        var (path, _) = await Pcsx2File();
        _extents = _ => 3;

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().BringAsync(path, Root, "Trazido", CancellationToken.None));

        Assert.Equal(MemoryCardProblem.Fragmented, e.Problem);
        Assert.Empty(VmcFiles());
    }

    [Fact]
    public async Task Bring_without_space_writes_nothing()
    {
        var (path, _) = await Pcsx2File();
        _free = 20L * 1024 * 1024;

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().BringAsync(path, Root, "Trazido", CancellationToken.None));

        Assert.Equal(MemoryCardProblem.StickFull, e.Problem);
        Assert.Equal(24, e.Needed);
        Assert.Empty(VmcFiles());
    }

    [Fact]
    public async Task Bring_does_not_touch_the_source_file()
    {
        var (path, _) = await Pcsx2File();
        var before = SHA256.HashData(await File.ReadAllBytesAsync(path));
        var date = File.GetLastWriteTimeUtc(path);

        await Store().BringAsync(path, Root, "Trazido", CancellationToken.None);

        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(path)));
        Assert.Equal(date, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task Bring_refuses_a_damaged_file_and_writes_nothing()
    {
        var (path, _) = await Pcsx2File();
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[100] ^= 0x10;   // the superblock changed, its ECC did not
        await File.WriteAllBytesAsync(path, bytes);

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().BringAsync(path, Root, "Trazido", CancellationToken.None));

        Assert.Equal(MemoryCardProblem.BadChecksum, e.Problem);
        Assert.Empty(VmcFiles());
    }

    [Fact]
    public async Task Bring_refuses_a_file_too_big_before_reading_it()
    {
        var path = Path.Combine(Pc, "grande.ps2");
        using (var fs = File.Create(path)) fs.SetLength(McCard.MaxFileBytes + 1L);

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().BringAsync(path, Root, "Trazido", CancellationToken.None));

        Assert.Equal(MemoryCardProblem.UnsupportedSize, e.Problem);
        Assert.Empty(VmcFiles());
    }

    [Theory]
    [InlineData(".bin.anterior")]
    [InlineData(".bin.troca")]
    public async Task A_name_with_a_kept_copy_is_refused_by_bring_and_by_create(string suffix)
    {
        var (path, _) = await Pcsx2File();
        var kept = Path.Combine(Root, "VMC", "Trazido" + suffix);
        await File.WriteAllTextAsync(kept, "cópia guardada");

        var bring = await Assert.ThrowsAsync<InvalidOperationException>(() => Store().BringAsync(path, Root, "Trazido", CancellationToken.None));
        var create = await Assert.ThrowsAsync<InvalidOperationException>(() => new VmcStore(_ => 1).CreateAsync(Root, "trazido", 8, CancellationToken.None));

        Assert.Equal(VmcStore.KeptCopyText, bring.Message);
        Assert.Equal(VmcStore.KeptCopyText, create.Message);
        Assert.Equal("cópia guardada", await File.ReadAllTextAsync(kept));
        Assert.Equal(["Trazido" + suffix], VmcFiles());
    }

    [Fact]
    public async Task Send_takes_a_card_whose_page_1_is_not_erased()
    {
        var b = await Card();
        for (int i = 0; i < 16; i++) b.Bytes[512 + i] = (byte)i;   // page 1 means nothing to the console
        await File.WriteAllBytesAsync(Path.Combine(Root, "VMC", "Origem.bin"), b.Bytes);
        var dest = Path.Combine(Pc, "Origem.ps2");

        await Store().SendAsync(Root, "Origem", dest, CancellationToken.None);

        var back = Pcsx2Card.ToOpl(await File.ReadAllBytesAsync(dest));
        Assert.Equal(b.Bytes[..512], back[..512]);
        Assert.Equal(b.Bytes[1024..], back[1024..]);
    }
}
