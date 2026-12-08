using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Ps1;

public class BlankVmcTests
{
    private const int Frame = 128;

    private static byte Xor(ReadOnlySpan<byte> frame)
    {
        byte x = 0;
        foreach (var b in frame[..0x7F]) x ^= b;
        return x;
    }

    [Fact]
    public void SizeHeaderAndChecksums()
    {
        var vmc = BlankVmc.Create();
        Assert.Equal(131072, vmc.Length);

        var f0 = vmc.AsSpan(0, Frame);
        Assert.Equal(0x4D, f0[0]);
        Assert.Equal(0x43, f0[1]);
        Assert.Equal(Xor(f0), f0[0x7F]);
        Assert.Equal(0x0E, f0[0x7F]);
        Assert.All(f0[2..0x7F].ToArray(), b => Assert.Equal(0, b));

        for (var i = 1; i <= 15; i++)
        {
            var f = vmc.AsSpan(i * Frame, Frame);
            Assert.Equal(new byte[] { 0xA0, 0, 0, 0 }, f[..4].ToArray());
            Assert.Equal(new byte[] { 0xFF, 0xFF }, f[8..10].ToArray());
            Assert.Equal(Xor(f), f[0x7F]);
            Assert.Equal(0xA0, f[0x7F]);
        }

        for (var i = 16; i <= 35; i++)
        {
            var f = vmc.AsSpan(i * Frame, Frame);
            Assert.Equal(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, f[..4].ToArray());
            Assert.Equal(new byte[] { 0xFF, 0xFF }, f[8..10].ToArray());
            Assert.Equal(Xor(f), f[0x7F]);
        }

        Assert.Equal(f0.ToArray(), vmc.AsSpan(63 * Frame, Frame).ToArray());

        // Everything not listed above is zero.
        var expectedNonZero = new HashSet<int> { 0, 1, 0x7F };
        for (var i = 1; i <= 35; i++)
            foreach (var o in new[] { 0, 1, 2, 3, 8, 9, 0x7F }) expectedNonZero.Add(i * Frame + o);
        foreach (var o in new[] { 0, 1, 0x7F }) expectedNonZero.Add(63 * Frame + o);
        for (var p = 0; p < vmc.Length; p++)
            if (!expectedNonZero.Contains(p)) Assert.True(vmc[p] == 0, $"byte {p:X} should be zero");
    }

    [Fact]
    public void ReturnsAFreshCopy()
    {
        var a = BlankVmc.Create();
        a[0] = 0;
        Assert.Equal(0x4D, BlankVmc.Create()[0]);
    }
}
