using System.Security.Cryptography;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Snes;

namespace PS2Kit.Core.Tests.Snes;

/// <summary>IPS and BPS patches built in the test, applied to made-up images.</summary>
public sealed class RomPatchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-snespatch-" + Guid.NewGuid().ToString("N"));

    public RomPatchTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static byte[] Ips(params byte[][] records) => [.. "PATCH"u8, .. records.SelectMany(r => r), .. "EOF"u8];

    private static byte[] Record(int offset, byte[] data) =>
        [(byte)(offset >> 16), (byte)(offset >> 8), (byte)offset, (byte)(data.Length >> 8), (byte)data.Length, .. data];

    private static byte[] Rle(int offset, int count, byte value) =>
        [(byte)(offset >> 16), (byte)(offset >> 8), (byte)offset, 0, 0, (byte)(count >> 8), (byte)count, value];

    [Fact]
    public void IPS_applies_records_and_RLE()
    {
        var rom = new byte[64];
        var output = RomPatch.Apply(rom, Ips(Record(2, [1, 2, 3]), Rle(10, 4, 0xAA)));
        Assert.Equal(64, output.Length);
        Assert.Equal([0, 0, 1, 2, 3, 0], output[..6]);
        Assert.Equal([0xAA, 0xAA, 0xAA, 0xAA, 0], output[10..15]);
        Assert.All(rom, b => Assert.Equal(0, b));
    }

    [Fact]
    public void IPS_that_grows_the_rom()
    {
        var output = RomPatch.Apply(new byte[16], Ips(Record(30, [5, 6])));
        Assert.Equal(32, output.Length);
        Assert.Equal([5, 6], output[30..]);
    }

    [Fact]
    public void IPS_with_truncation()
    {
        byte[] patch = [.. Ips(Record(0, [1])), 0, 0, 8];
        Assert.Equal(8, RomPatch.Apply(new byte[16], patch).Length);
    }

    [Theory]
    [InlineData(new byte[] { 0x50, 0x41, 0x54, 0x43, 0x48, 0, 0, 1, 0, 9, 1 })]      // record longer than the file
    [InlineData(new byte[] { 0x50, 0x41, 0x54, 0x43, 0x48, 0, 0, 1 })]               // no EOF
    [InlineData(new byte[] { 0x50, 0x41, 0x54, 0x43, 0x48, 0xFF, 0xFF, 0xFF, 0, 0, 0xFF, 0xFF, 1, 0x45, 0x4F, 0x46 })] // past the limit
    public void A_damaged_IPS_is_refused(byte[] patch) =>
        Assert.Throws<RomPatchException>(() => RomPatch.Apply(new byte[64], patch));

    // ---- BPS

    private static void Number(List<byte> o, long data)
    {
        while (true)
        {
            var x = (byte)(data & 0x7F);
            data >>= 7;
            if (data == 0)
            {
                o.Add((byte)(0x80 | x));
                break;
            }
            o.Add(x);
            data--;
        }
    }

    /// <summary>A BPS from <paramref name="source"/> that uses all four actions; <paramref name="target"/> is the result it must give.</summary>
    private static byte[] Bps(byte[] source, out byte[] target)
    {
        var t = new List<byte>();
        var o = new List<byte>("BPS1"u8.ToArray());
        var actions = new List<byte>();
        // SourceRead 100
        Number(actions, (100 - 1) << 2 | 0);
        t.AddRange(source[..100]);
        // TargetRead "PTBR"
        Number(actions, (4 - 1) << 2 | 1);
        actions.AddRange("PTBR"u8.ToArray());
        t.AddRange("PTBR"u8.ToArray());
        // SourceCopy 20 bytes from offset 10 (relative +10)
        Number(actions, (20 - 1) << 2 | 2);
        Number(actions, 10 << 1);
        t.AddRange(source[10..30]);
        // TargetCopy 12 bytes from target offset 100 (overlapping copy of "PTBR")
        Number(actions, (12 - 1) << 2 | 3);
        Number(actions, 100 << 1);
        for (var i = 0; i < 12; i++) t.Add(t[100 + i]);
        // SourceRead of the rest: the result keeps the size of the cartridge
        var rest = source.Length - t.Count;
        Number(actions, (long)(rest - 1) << 2 | 0);
        t.AddRange(source[t.Count..]);
        target = t.ToArray();
        Number(o, source.Length);
        Number(o, target.Length);
        Number(o, 0);
        o.AddRange(actions);
        o.AddRange(BitConverter.GetBytes(Crc32.Compute(source)));
        o.AddRange(BitConverter.GetBytes(Crc32.Compute(target)));
        o.AddRange(BitConverter.GetBytes(Crc32.Compute(o.ToArray())));
        return o.ToArray();
    }

    [Fact]
    public void BPS_applies_and_checks_the_three_crcs()
    {
        var source = SnesTestRoms.LoRom("BPS");
        var patch = Bps(source, out var target);
        Assert.Equal(target, RomPatch.Apply(source, patch));

        var badPatchCrc = (byte[])patch.Clone();
        badPatchCrc[^1] ^= 1;
        Assert.Throws<RomPatchException>(() => RomPatch.Apply(source, badPatchCrc));

        var badTarget = (byte[])patch.Clone();
        badTarget[^8] ^= 1;   // target CRC, with the patch CRC fixed again
        Array.Copy(BitConverter.GetBytes(Crc32.Compute(badTarget.AsSpan(0, badTarget.Length - 4))), 0, badTarget, badTarget.Length - 4, 4);
        Assert.Throws<RomPatchException>(() => RomPatch.Apply(source, badTarget));
    }

    [Fact]
    public void A_BPS_of_another_rom_is_refused_with_the_reason()
    {
        var rom = SnesRom.Read(SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("A")));
        var patch = Path.Combine(_dir, "t.bps");
        File.WriteAllBytes(patch, Bps(SnesTestRoms.LoRom("OUTRA"), out _));
        var check = RomPatch.Check(patch, rom);
        Assert.False(check.Ok);
        Assert.Contains("outra versão do jogo", check.Problem);
        Assert.Throws<RomPatchException>(() => RomPatch.ApplyTo(rom, patch));
    }

    [Fact]
    public void The_patch_applies_to_the_rom_without_copier_header()
    {
        var plain = SnesTestRoms.LoRom("COPIADORA");
        var rom = SnesRom.Read(SnesTestRoms.Write(_dir, "c.smc", SnesTestRoms.WithCopierHeader(plain)));
        var patch = Path.Combine(_dir, "t.bps");
        File.WriteAllBytes(patch, Bps(plain, out var target));
        Assert.True(RomPatch.Check(patch, rom).Ok);
        Assert.Equal(target, RomPatch.ApplyTo(rom, patch));
    }

    [Fact]
    public void Another_kind_of_file_is_refused()
    {
        var rom = SnesRom.Read(SnesTestRoms.Write(_dir, "a.sfc", SnesTestRoms.LoRom("A")));
        var patch = Path.Combine(_dir, "x.ips");
        File.WriteAllBytes(patch, [1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.Equal(RomPatch.UnknownKindText, RomPatch.Check(patch, rom).Problem);
    }

    [Fact]
    public async Task The_original_rom_does_not_change_and_the_stick_gets_the_translation()
    {
        var plain = SnesTestRoms.LoRom("ORIGINAL", 64 * 1024);
        var path = SnesTestRoms.Write(_dir, "orig.sfc", plain);
        var before = SHA256.HashData(File.ReadAllBytes(path));
        var patch = Path.Combine(_dir, "pt.ips");
        File.WriteAllBytes(patch, Ips(Record(0x100, [0x50, 0x54])));
        var stick = Path.Combine(_dir, "stick");
        Directory.CreateDirectory(stick);
        var elf = Path.Combine(_dir, "emu.elf");
        File.WriteAllBytes(elf, [0x7F, 0x45, 0x4C, 0x46, 1]);
        var rom = SnesRom.Read(path);

        var plainGame = await SnesInstaller.InstallAsync(new SnesGame(rom, "Original"), stick, elf, null, CancellationToken.None);
        var done = await SnesInstaller.InstallAsync(new SnesGame(rom, "Original (traduzido)", patch), stick, elf, null, CancellationToken.None);

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal("orig_traduzido.sfc", done.RomFileName);
        Assert.NotEqual(plainGame.AppsFolder, done.AppsFolder);
        Assert.NotEqual(plainGame.ElfName, done.ElfName);
        var written = File.ReadAllBytes(done.RomPath);
        Assert.Equal(plain.Length, written.Length);
        Assert.Equal([0x50, 0x54], written[0x100..0x102]);
        Assert.Equal(plain, File.ReadAllBytes(plainGame.RomPath));
    }
}
