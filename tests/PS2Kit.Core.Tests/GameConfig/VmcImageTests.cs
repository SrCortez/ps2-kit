using System.Buffers.Binary;
using System.Text;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

public class VmcImageTests
{
    private static readonly DateTime Now = new(2026, 12, 5, 14, 30, 45, DateTimeKind.Utc);

    private static async Task<byte[]> Make(int mb)
    {
        var ms = new MemoryStream();
        await VmcImage.WriteAsync(ms, mb, Now, CancellationToken.None);
        return ms.ToArray();
    }

    private static uint U32(byte[] b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset));
    private static ushort U16(byte[] b, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(offset));
    private static uint FatEntry(byte[] b, int firstFatCluster, int index) => U32(b, (firstFatCluster + index / 256) * 1024 + (index % 256) * 4);

    [Fact]
    public async Task Eight_mb_superblock_values()
    {
        var b = await Make(8);
        Assert.Equal("Sony PS2 Memory Card Format 1.2.0.0", Encoding.ASCII.GetString(b, 0, 35));
        Assert.Equal(0, b[35]);
        Assert.Equal(512, U16(b, 40));
        Assert.Equal(2, U16(b, 42));
        Assert.Equal(16, U16(b, 44));
        Assert.Equal(8192u, U32(b, 48));
        Assert.Equal(41u, U32(b, 52));
        Assert.Equal(8135u, U32(b, 56));
        Assert.Equal(0u, U32(b, 60));
        Assert.Equal(1023u, U32(b, 64));
        Assert.Equal(1022u, U32(b, 68));
        Assert.Equal(8u, U32(b, 80));
        Assert.Equal(0xFFFFFFFFu, U32(b, 84));
        Assert.Equal(0xFFFFFFFFu, U32(b, 208));
        Assert.Equal(0xFFFFFFFFu, U32(b, 332));
        Assert.Equal(2, b[336]);
        Assert.Equal(0x2B, b[337]);
        Assert.Equal(1024u, U32(b, 340));
        Assert.Equal(256u, U32(b, 344));
        Assert.Equal(8u, U32(b, 348));
        Assert.Equal(1u, U32(b, 352));
        Assert.Equal(8001u, U32(b, 368));
        Assert.Equal(0xFFFFFFFFu, U32(b, 380));
        // the rest of the cluster after the 384-byte struct stays erased
        Assert.All(b.AsSpan(384, 640).ToArray(), x => Assert.Equal(0xFF, x));
    }

    [Fact]
    public async Task Eight_mb_fat_layout()
    {
        var b = await Make(8);
        // the indirect FAT cluster (8) lists FAT clusters 9..40, the rest of it is zero
        for (var i = 0; i < 32; i++) Assert.Equal((uint)(9 + i), U32(b, 8 * 1024 + i * 4));
        Assert.Equal(0u, U32(b, 8 * 1024 + 32 * 4));
        Assert.Equal(0xFFFFFFFFu, FatEntry(b, 9, 0));
        Assert.Equal(0x7FFFFFFFu, FatEntry(b, 9, 1));
        Assert.Equal(0x7FFFFFFFu, FatEntry(b, 9, 8134));
        Assert.Equal(0u, FatEntry(b, 9, 8135));
    }

    [Fact]
    public async Task Root_has_dot_and_dotdot()
    {
        var b = await Make(8);
        var root = 41 * 1024;
        Assert.Equal(0x8427, U16(b, root));
        Assert.Equal(2u, U32(b, root + 4));
        Assert.Equal(".", Encoding.ASCII.GetString(b, root + 64, 1));
        Assert.Equal(0, b[root + 65]);
        Assert.Equal(0xA426, U16(b, root + 512));
        Assert.Equal(2u, U32(b, root + 512 + 4));
        Assert.Equal("..", Encoding.ASCII.GetString(b, root + 512 + 64, 2));
        // date: sec, min, hour, day, month (decimal), year u16 at +8 (created) and +24 (modified)
        Assert.Equal(new byte[] { 0, 45, 30, 14, 5, 12 }, b.AsSpan(root + 8, 6).ToArray());
        Assert.Equal(2026, U16(b, root + 14));
        Assert.Equal(b.AsSpan(root + 8, 8).ToArray(), b.AsSpan(root + 24, 8).ToArray());
    }

    [Fact]
    public async Task Size_is_exact_and_rest_is_ff()
    {
        var b = await Make(8);
        Assert.Equal(8388608, b.Length);
        Assert.All(b.AsSpan(1024, 1024).ToArray(), x => Assert.Equal(0xFF, x));
        Assert.All(b.AsSpan(42 * 1024, 1024).ToArray(), x => Assert.Equal(0xFF, x));
        Assert.All(b.AsSpan(b.Length - 1024).ToArray(), x => Assert.Equal(0xFF, x));
    }

    [Fact]
    public async Task Sixty_four_mb_is_consistent()
    {
        var b = await Make(64);
        Assert.Equal(64 * 1048576, b.Length);
        Assert.Equal(65536u, U32(b, 48));
        Assert.Equal(265u, U32(b, 52));            // 8 + ifc_length 1 + fat_length 256
        Assert.Equal(65520u - 265u, U32(b, 56));
        Assert.Equal(8u, U32(b, 80));
        Assert.Equal(0xFFFFFFFFu, U32(b, 84));
        Assert.Equal(9u, U32(b, 8 * 1024));
        Assert.Equal(264u, U32(b, 8 * 1024 + 255 * 4));
        Assert.Equal(65001u, U32(b, 368));
        Assert.Equal(0xFFFFFFFFu, FatEntry(b, 9, 0));
        Assert.Equal(0x7FFFFFFFu, FatEntry(b, 9, 65254));
        Assert.Equal(0u, FatEntry(b, 9, 65255));
    }

    [Fact]
    public async Task Read_accepts_own_and_refuses_junk()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vmc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var own = Path.Combine(dir, "meu_card.bin");
            await File.WriteAllBytesAsync(own, await Make(8));
            Assert.Equal(new VmcInfo("meu_card", 8), VmcImage.Read(own));

            var zeros = Path.Combine(dir, "zeros.bin");
            await File.WriteAllBytesAsync(zeros, new byte[8 * 1048576]);
            Assert.Null(VmcImage.Read(zeros));

            var small = Path.Combine(dir, "small.bin");
            await File.WriteAllBytesAsync(small, new byte[1000]);
            Assert.Null(VmcImage.Read(small));

            // valid header but the file is the wrong size
            var bytes = await Make(8);
            var wrong = Path.Combine(dir, "wrong.bin");
            await File.WriteAllBytesAsync(wrong, bytes.AsSpan(0, 4 * 1048576).ToArray());
            Assert.Null(VmcImage.Read(wrong));

            Assert.Null(VmcImage.Read(Path.Combine(dir, "missing.bin")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
