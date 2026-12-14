using System.Buffers.Binary;
using System.Text;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Games;

public sealed class BootElfTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-elf-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch { /* best effort */ }
    }

    /// <summary>A program with one loadable piece at <paramref name="address"/> holding <paramref name="words"/>.</summary>
    internal static byte[] Elf(uint address, params uint[] words)
    {
        var b = new byte[84 + words.Length * 4];
        "\u007fELF"u8.CopyTo(b);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(28), 52);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(42), 32);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(52), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(56), 84);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(60), address);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(68), (uint)words.Length * 4);
        for (var i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(84 + i * 4), words[i]);
        return b;
    }

    private static InstalledGame Game(string path, GameStorage storage = GameStorage.IsoDvd) =>
        new(new GameCode("SLUS_000.01"), "Jogo", storage, path, 1, []);

    private string Iso(byte[] elf) => new TestIsoBuilder()
        .AddRootFile("SYSTEM.CNF;1", Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\SLUS_000.01;1\r\nVER = 1.00\r\n"))
        .AddRootFile("SLUS_000.01;1", elf).Build(_tmp);

    [Fact]
    public void Crc_xors_the_words_and_ignores_the_tail()
    {
        Assert.Equal(3u, new BootElf([1, 0, 0, 0, 2, 0, 0, 0]).Crc);
        Assert.Equal(3u, new BootElf([1, 0, 0, 0, 2, 0, 0, 0, 9]).Crc);
    }

    [Fact]
    public void Of_reads_the_boot_program_of_an_iso()
    {
        var elf = BootElf.Of(Game(Iso(Elf(0x100000, 7, 0x0C040000))), default);
        Assert.NotNull(elf);
        Assert.True(elf.HasHook("90100004 0C040000"));
        Assert.False(elf.HasHook("90100000 0C040000"));
        Assert.Null(elf.HasHook("90100008 0C040000")); // past the end
        Assert.Null(elf.HasHook("zz"));
    }

    [Fact]
    public void A_file_that_is_not_a_program_says_nothing_about_hooks()
    {
        Assert.Null(new BootElf([1, 2, 3]).HasHook("90100000 0C040000"));
        var lying = Elf(0x100000, 7);
        BinaryPrimitives.WriteUInt16LittleEndian(lying.AsSpan(44), ushort.MaxValue); // more entries than the file has
        BinaryPrimitives.WriteUInt32LittleEndian(lying.AsSpan(56), uint.MaxValue);   // data past the end
        Assert.Null(new BootElf(lying).HasHook("90100000 0C040000"));
        Assert.Null(new BootElf(lying).HasHook("90900000 0C040000"));
    }

    [Fact]
    public void What_cannot_be_read_is_null()
    {
        Assert.Null(BootElf.Of(Game(Iso([1]), GameStorage.Ul), default));
        Assert.Null(BootElf.Of(Game(Path.Combine(_tmp, "nao-existe.iso")), default));
        var broken = Path.Combine(_tmp, "quebrada.iso");
        File.WriteAllBytes(broken, new byte[40_000]);
        Assert.Null(BootElf.Of(Game(broken), default));
        var iso = new TestIsoBuilder().AddRootFile("OUTRO.TXT;1", [1]).Build(_tmp);
        Assert.Null(BootElf.Of(Game(iso), default));
        Assert.ThrowsAny<OperationCanceledException>(() => BootElf.Of(Game(iso), new CancellationToken(true)));
    }
}
