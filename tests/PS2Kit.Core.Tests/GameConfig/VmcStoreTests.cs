using PS2Kit.Core.Client;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

public class VmcStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vmcstore-" + Guid.NewGuid().ToString("N"));

    public VmcStoreTests() => Directory.CreateDirectory(_root);
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    [Fact]
    public async Task Create_writes_valid_card_and_lists_it()
    {
        var store = new VmcStore(_ => 1);
        var e = await store.CreateAsync(_root, "SLUS_123.45_0", 8, CancellationToken.None);
        Assert.Equal(new VmcEntry("SLUS_123.45_0", 8, true, false), e);
        Assert.True(File.Exists(Path.Combine(_root, "VMC", "SLUS_123.45_0.bin")));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "VMC"), "*.part"));
        Assert.Equal([e], store.List(_root));
    }

    [Fact]
    public void Bad_vmc_names_are_refused()
    {
        foreach (var bad in new[] { "", "   ", new string('a', 32), "ação", "a/b", "a:b", "x ", " x", "CON", "con", "a.", "a\tb" })
            Assert.NotNull(VmcStore.NameProblem(bad));
        foreach (var good in new[] { "generic_0", "SLUS_123.45_0", new string('a', 31), "meu card" })
            Assert.Null(VmcStore.NameProblem(good));
    }

    [Fact]
    public async Task Existing_name_is_refused()
    {
        var store = new VmcStore(_ => 1);
        await store.CreateAsync(_root, "a", 8, CancellationToken.None);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => store.CreateAsync(_root, "A", 8, CancellationToken.None));
        Assert.Equal(VmcStore.ExistsText, ex.Message);
    }

    [Fact]
    public async Task Bad_name_throws_argument_exception()
    {
        var store = new VmcStore(_ => 1);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateAsync(_root, "a/b", 8, CancellationToken.None));
    }

    [Fact]
    public async Task Fragmented_new_vmc_is_deleted_and_explained()
    {
        var store = new VmcStore(_ => 2);
        var ex = await Assert.ThrowsAsync<StickEditException>(() => store.CreateAsync(_root, "frag", 8, CancellationToken.None));
        Assert.Equal(VmcStore.FragmentedText, ex.Message);
        Assert.False(File.Exists(Path.Combine(_root, "VMC", "frag.bin")));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "VMC")));
    }

    [Fact]
    public async Task Failure_after_the_move_leaves_neither_bin_nor_part()
    {
        var store = new VmcStore(_ => throw new IOException("extent query failed"));
        await Assert.ThrowsAsync<StickEditException>(() => store.CreateAsync(_root, "boom", 8, CancellationToken.None));
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "VMC")));
    }

    [Fact]
    public async Task Missing_root_throws_stick_missing()
    {
        var store = new VmcStore(_ => 1);
        var gone = Path.Combine(_root, "naoexiste");
        var ex = await Assert.ThrowsAsync<StickEditException>(() => store.CreateAsync(gone, "a", 8, CancellationToken.None));
        Assert.Equal(StickGameEdits.StickMissingText, ex.Message);
    }

    [Fact]
    public async Task Io_failure_is_explained_and_leaves_no_part_file()
    {
        // a file named VMC where the folder should go makes the creation fail
        await File.WriteAllTextAsync(Path.Combine(_root, "VMC"), "x");
        var store = new VmcStore(_ => 1);
        var ex = await Assert.ThrowsAsync<StickEditException>(() => store.CreateAsync(_root, "a", 8, CancellationToken.None));
        Assert.Equal(VmcStore.CreateFailedText, ex.Message);
    }

    [Fact]
    public void List_is_empty_without_vmc_folder()
    {
        Assert.Empty(new VmcStore(_ => 1).List(_root));
    }

    [Fact]
    public async Task List_marks_invalid_and_fragmented()
    {
        var vmc = Path.Combine(_root, "VMC");
        Directory.CreateDirectory(vmc);
        await File.WriteAllBytesAsync(Path.Combine(vmc, "lixo.bin"), new byte[5000]);
        await new VmcStore(_ => 1).CreateAsync(_root, "bom", 8, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(vmc, "nota.txt"), "x");

        var list = new VmcStore(p => p.EndsWith("bom.bin") ? 3 : 1).List(_root);
        Assert.Equal(2, list.Count);
        Assert.Equal("bom", list[0].Name);
        Assert.True(list[0].Valid);
        Assert.True(list[0].Fragmented);
        Assert.Equal("lixo", list[1].Name);
        Assert.False(list[1].Valid);
        Assert.False(list[1].Fragmented);
    }

    [Fact]
    public async Task A_card_the_drive_did_not_keep_is_refused_and_leaves_nothing()
    {
        PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = path => { var b = File.ReadAllBytes(path); b[0] ^= 0xFF; return new MemoryStream(b); };
        try
        {
            var e = await Assert.ThrowsAsync<StickEditException>(() => new VmcStore(_ => 1).CreateAsync(_root, "a", 8, CancellationToken.None));
            Assert.Equal(PS2Kit.Core.Copy.WriteNotKeptException.Text, e.Message);
        }
        finally { PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = null; }
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "VMC")));
    }
}
