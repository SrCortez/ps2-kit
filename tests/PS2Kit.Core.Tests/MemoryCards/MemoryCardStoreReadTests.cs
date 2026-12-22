using PS2Kit.Core.Client;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>Opening a card of the stick and exporting a save to the computer. A temporary folder plays the stick and the PC.</summary>
public sealed class MemoryCardStoreReadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-mc-" + Guid.NewGuid().ToString("N"));
    private readonly string _pc;
    private int _extents = 1;

    public MemoryCardStoreReadTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "VMC"));
        _pc = Path.Combine(_root, "pc");
        Directory.CreateDirectory(_pc);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private MemoryCardStore Store() => new(_ => _extents, _ => long.MaxValue, () => CardBuilder.Made);

    private async Task<CardBuilder> PutCard(string name = "Cartao")
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("BASLUS-20312GAME1", [("icon.sys", CardBuilder.Icon("Jogo", "Um")), ("dados", CardBuilder.Data(5000, 1))], CardBuilder.Made);
        b.AddSave("BESLES-50000X", [("x", CardBuilder.Data(10, 2))], CardBuilder.Made);
        await File.WriteAllBytesAsync(Path.Combine(_root, "VMC", name + ".bin"), b.Bytes);
        return b;
    }

    [Fact]
    public async Task Open_lists_the_saves_of_the_bin()
    {
        await PutCard();

        var c = Store().Open(_root, "Cartao");

        Assert.Equal("Cartao", c.Name);
        Assert.Equal(8, c.SizeMb);
        Assert.Equal(["BASLUS-20312GAME1", "BESLES-50000X"], c.Saves.Select(s => s.Folder));
        Assert.Equal(8001, c.TotalKb);
        Assert.Equal(8001 - 2 - 2 - 1 - 5 - 2 - 1, c.FreeKb);   // root of 4 entries: 2 clusters
        Assert.True(c.CanWrite);
        Assert.Null(c.PreviousDate);
        Assert.Equal(64, c.Fingerprint.Length);
    }

    [Fact]
    public async Task Open_changes_neither_bytes_nor_date_of_the_card()
    {
        await PutCard();
        var path = Path.Combine(_root, "VMC", "Cartao.bin");
        var when = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, when);
        var before = await File.ReadAllBytesAsync(path);

        Store().Open(_root, "Cartao");

        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Equal(when, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task Open_works_with_a_fragmented_card()
    {
        await PutCard();
        _extents = 5;
        Assert.Equal(2, Store().Open(_root, "Cartao").Saves.Count);
    }

    [Fact]
    public void Open_without_the_stick_says_so()
    {
        var e = Assert.Throws<StickEditException>(() => Store().Open(Path.Combine(_root, "sumiu"), "Cartao"));
        Assert.Equal(StickGameEdits.StickMissingText, e.Message);
    }

    [Fact]
    public void Open_refuses_a_file_bigger_than_the_limit_before_reading()
    {
        using (var fs = File.Create(Path.Combine(_root, "VMC", "Grande.bin"))) fs.SetLength(70L * 1024 * 1024);

        var e = Assert.Throws<MemoryCardException>(() => Store().Open(_root, "Grande"));
        Assert.Equal(MemoryCardProblem.UnsupportedSize, e.Problem);
    }

    [Fact]
    public async Task Damaged_or_interrupted_card_cannot_be_written()
    {
        var b = await PutCard();
        b.SetFat(b.FileCluster("BESLES-50000X", "x"), 0x7FFFFFFF);
        await File.WriteAllBytesAsync(Path.Combine(_root, "VMC", "Cartao.bin"), b.Bytes);

        Assert.False(Store().Open(_root, "Cartao").CanWrite);
    }

    [Theory]
    [InlineData("..\\x")]
    [InlineData("../x")]
    [InlineData("sub\\x")]
    [InlineData("")]
    public void Card_name_cannot_leave_the_vmc_folder(string name)
    {
        File.WriteAllBytes(Path.Combine(_root, "x.bin"), [1]);
        Assert.Throws<ArgumentException>(() => Store().Open(_root, name));
    }

    [Fact]
    public async Task Export_writes_a_psu_equal_to_the_save_and_no_part_is_left()
    {
        var b = await PutCard();
        var dest = Path.Combine(_pc, "save.psu");

        await Store().ExportAsync(_root, "Cartao", "BASLUS-20312GAME1", dest, CancellationToken.None);

        var save = PsuFile.Read(await File.ReadAllBytesAsync(dest));
        Assert.Equal(b.ReadFile("BASLUS-20312GAME1", "dados"), save.Files.Single(f => f.Name == "dados").Data);
        Assert.Equal(b.ReadFile("BASLUS-20312GAME1", "icon.sys"), save.Files.Single(f => f.Name == "icon.sys").Data);
        Assert.Equal(["save.psu"], Directory.GetFiles(_pc).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Export_replaces_a_file_the_user_chose_to_replace()
    {
        await PutCard();
        var dest = Path.Combine(_pc, "save.psu");
        await File.WriteAllTextAsync(dest, "antigo");

        await Store().ExportAsync(_root, "Cartao", "BESLES-50000X", dest, CancellationToken.None);

        Assert.True(PsuFile.LooksLikePsu(await File.ReadAllBytesAsync(dest)));
    }

    [Fact]
    public async Task Export_failure_leaves_no_part_and_keeps_an_existing_file()
    {
        await PutCard();
        var missing = Path.Combine(_pc, "nao-existe", "save.psu");

        var e = await Assert.ThrowsAsync<MemoryCardException>(() =>
            Store().ExportAsync(_root, "Cartao", "BESLES-50000X", missing, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.PcWriteFailed, e.Problem);
        Assert.Empty(Directory.GetFiles(_pc, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Export_of_a_damaged_save_writes_nothing()
    {
        var b = await PutCard();
        b.SetFat(b.FileCluster("BESLES-50000X", "x"), 0x7FFFFFFF);
        await File.WriteAllBytesAsync(Path.Combine(_root, "VMC", "Cartao.bin"), b.Bytes);
        var dest = Path.Combine(_pc, "save.psu");
        await File.WriteAllTextAsync(dest, "antigo");

        var e = await Assert.ThrowsAsync<MemoryCardException>(() =>
            Store().ExportAsync(_root, "Cartao", "BESLES-50000X", dest, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.SaveDamaged, e.Problem);
        Assert.Equal("antigo", await File.ReadAllTextAsync(dest));
        Assert.Single(Directory.GetFiles(_pc));
    }

    [Fact]
    public async Task Cancelled_export_leaves_nothing()
    {
        await PutCard();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store().ExportAsync(_root, "Cartao", "BESLES-50000X", Path.Combine(_pc, "s.psu"), cts.Token));

        Assert.Empty(Directory.GetFiles(_pc));
    }

    [Theory]
    [InlineData("BASLUS-20312GAME1", "BASLUS-20312GAME1.psu")]
    [InlineData("a:b*c?d", "a_b_c_d.psu")]
    [InlineData("x|y\"z<>", "x_y_z__.psu")]
    [InlineData("CON", "_CON.psu")]
    [InlineData("nul.x", "_nul.x.psu")]
    [InlineData("COM1", "_COM1.psu")]
    public void Suggested_name_is_safe_for_windows(string folder, string expected) =>
        Assert.Equal(expected, MemoryCardStore.SuggestedFileName(folder));

    [Theory]
    [InlineData("MEU SAVE", "dados")]
    [InlineData("BASLUS-20312", "meu arquivo")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", "dados")]   // 32 letters, the whole field
    public async Task Export_takes_names_the_console_wrote_even_if_import_would_refuse_them(string folder, string file)
    {
        Assert.Equal(32, "ABCDEFGHIJKLMNOPQRSTUVWXYZ012345".Length);
        var b = await CardBuilder.NewAsync(8);
        b.AddSave(folder, [(file, CardBuilder.Data(3000, 9))], CardBuilder.Made);
        await File.WriteAllBytesAsync(Path.Combine(_root, "VMC", "Cartao.bin"), b.Bytes);
        var dest = Path.Combine(_pc, "save.psu");

        await Store().ExportAsync(_root, "Cartao", folder, dest, CancellationToken.None);

        var bytes = await File.ReadAllBytesAsync(dest);
        Assert.Equal(folder, McEntry.Read(bytes).Name);
        Assert.Equal(file, McEntry.Read(bytes.AsSpan(3 * 512)).Name);
        Assert.Equal(CardBuilder.Data(3000, 9), bytes[(4 * 512)..(4 * 512 + 3000)]);
        Assert.Equal(["save.psu"], Directory.GetFiles(_pc).Select(Path.GetFileName));
    }

    [Fact]
    public void A_bin_too_big_is_refused_before_it_is_read()
    {
        var path = Path.Combine(_root, "VMC", "Grande.bin");
        using (var fs = File.Create(path)) fs.SetLength(int.MaxValue + 1L);   // more than an array can hold: reading it would fail otherwise
        try
        {
            var e = Assert.Throws<MemoryCardException>(() => Store().Open(_root, "Grande"));
            Assert.Equal(MemoryCardProblem.UnsupportedSize, e.Problem);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
