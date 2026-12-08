using System.Diagnostics;
using PS2Kit.Core.Capacity;

namespace PS2Kit.Core.Tests.Capacity;

/// <summary>The real store, in a temp folder and with at most a few MiB. Never a removable drive.</summary>
public sealed class FolderTestStoreTests : IDisposable
{
    private const long Mib = 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-cap-" + Guid.NewGuid().ToString("N"));
    private string Own => Path.Combine(_root, "_teste_ps2kit");

    public FolderTestStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* best effort */ }
    }

    private FolderTestStore Store() => FolderTestStore.ForFolder(_root);

    /// <summary>Caps the free space, so the test never fills the disk that holds the temp folder.</summary>
    private sealed class Capped(ITestStore inner, long free) : ITestStore
    {
        public long FreeBytes => Math.Min(inner.FreeBytes, free);
        public long TotalBytes => Math.Min(inner.TotalBytes, free);
        public uint? VolumeSerial => inner.VolumeSerial;
        public bool HasUserFiles => inner.HasUserFiles;
        public Stream Create(string name) => inner.Create(name);
        public Stream OpenUncached(string name) => inner.OpenUncached(name);
        public void DeleteAll() => inner.DeleteAll();
    }

    [Fact]
    public async Task Full_run_on_real_files_is_genuine_and_leaves_nothing()
    {
        var r = await new CapacityTester(new Capped(Store(), 5 * Mib), 2 * Mib, 0).RunAsync(null, default);
        Assert.Equal(new CapacityResult(true, 5 * Mib, 5 * Mib, false), r);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void Uncached_read_returns_the_written_bytes_seeks_and_ends()
    {
        var store = Store();
        var data = new byte[3 * Mib];
        new Random(5).NextBytes(data);
        var name = TestFileName.For(0);
        using (var s = store.Create(name)) s.Write(data);

        using var r = store.OpenUncached(name);
        var got = new byte[2 * Mib];
        r.Position = Mib;
        r.ReadExactly(got);
        Assert.True(got.AsSpan().SequenceEqual(data.AsSpan((int)Mib)));
        Assert.Equal(0, r.Read(got));
        r.Position = 1;
        Assert.Throws<ArgumentException>(() => r.Read(got));
    }

    [Fact]
    public void Truncated_file_ends_instead_of_failing()
    {
        var store = Store();
        using (var s = store.Create(TestFileName.For(0))) s.Write(new byte[5000]);
        using var r = store.OpenUncached(TestFileName.For(0));
        Assert.Equal(5000, r.ReadAtLeast(new byte[Mib], (int)Mib, throwOnEndOfStream: false));
    }

    [Fact]
    public void Only_drive_roots_are_accepted_from_outside()
    {
        Assert.Throws<ArgumentException>(() => new FolderTestStore(_root));
        Assert.Throws<ArgumentException>(() => new FolderTestStore("C:"));
        Assert.Throws<ArgumentException>(() => FolderTestStore.CleanLeftovers(_root));
    }

    [Fact]
    public void Total_size_and_serial_are_read()
    {
        var store = Store();
        Assert.True(store.TotalBytes >= store.FreeBytes && store.TotalBytes > 0);
        Assert.NotNull(store.VolumeSerial);
        Assert.Equal(store.VolumeSerial, Store().VolumeSerial);
    }

    [Fact]
    public void Cleanup_of_a_drive_that_is_gone_fails_instead_of_looking_done() =>
        Assert.ThrowsAny<IOException>(FolderTestStore.ForFolder(Path.Combine(_root, "nao-existe")).DeleteAll);

    [Fact]
    public void Cleanup_tries_every_file_and_then_reports_the_first_error()
    {
        Directory.CreateDirectory(Own);
        var files = Enumerable.Range(0, 3).Select(i => Path.Combine(Own, TestFileName.For(i))).ToArray();
        foreach (var f in files) File.WriteAllText(f, "x");
        using (new FileStream(files[0], FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(Store().DeleteAll);
        Assert.Equal([true, false, false], files.Select(File.Exists));
    }

    [Theory]
    [InlineData("foto.jpg")]
    [InlineData(@"..\ps2kit-00000.tst")]
    [InlineData("ps2kit-0.tst")]
    public void Names_outside_the_pattern_are_refused(string name)
    {
        Assert.Throws<ArgumentException>(() => Store().Create(name));
        Assert.Throws<ArgumentException>(() => Store().OpenUncached(name));
        Assert.False(Directory.Exists(Own));
    }

    [Fact]
    public void Cleanup_deletes_only_its_own_files()
    {
        Directory.CreateDirectory(Path.Combine(Own, "sub"));
        var mine = Path.Combine(Own, TestFileName.For(0));
        string[] keep =
        [
            Path.Combine(Own, "foto.jpg"),
            Path.Combine(Own, "sub", TestFileName.For(1)),
            Path.Combine(_root, TestFileName.For(2)),
            Path.Combine(Own, TestFileName.For(3) + ".bak"),
        ];
        foreach (var f in keep.Append(mine)) File.WriteAllText(f, "x");
        Store().DeleteAll();
        Assert.False(File.Exists(mine));
        Assert.All(keep, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task Leftover_of_a_crashed_run_is_cleaned_by_CleanLeftovers_and_by_the_next_run()
    {
        void Leave()
        {
            Directory.CreateDirectory(Own);
            File.WriteAllText(Path.Combine(Own, TestFileName.For(0)), "resto");
        }

        Leave();
        Assert.False(Store().HasUserFiles);
        Assert.True(FolderTestStore.CleanLeftoversIn(_root));
        Assert.False(Directory.Exists(Own));
        Assert.False(FolderTestStore.CleanLeftoversIn(_root));

        Leave();
        Assert.True((await new CapacityTester(new Capped(Store(), Mib), Mib, 0).RunAsync(null, default)).Genuine);
        Assert.False(Directory.Exists(Own));
    }

    [Fact]
    public void Own_folder_that_is_a_link_is_never_followed()
    {
        var target = Path.Combine(_root, "alvo");
        Directory.CreateDirectory(target);
        var victim = Path.Combine(target, TestFileName.For(0));
        File.WriteAllText(victim, "x");
        // A junction needs no elevation, unlike a symbolic link.
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Own}\" \"{target}\"")
               { CreateNoWindow = true })!)
            p.WaitForExit();
        Assert.True(File.GetAttributes(Own).HasFlag(FileAttributes.ReparsePoint));

        var store = Store();
        Assert.True(store.HasUserFiles);
        Assert.Throws<IOException>(store.DeleteAll);
        Assert.Throws<IOException>(() => store.Create(TestFileName.For(1)));
        Assert.True(File.Exists(victim));
        Directory.Delete(Own);   // removes only the junction
    }

    [Fact]
    public void User_files_rules()
    {
        var store = Store();
        Directory.CreateDirectory(Path.Combine(_root, "vazia", "dentro"));
        var svi = Directory.CreateDirectory(Path.Combine(_root, "System Volume Information")).FullName;
        File.WriteAllText(Path.Combine(svi, "IndexerVolumeGuid"), "x");
        Directory.CreateDirectory(Own);
        File.WriteAllText(Path.Combine(Own, TestFileName.For(0)), "x");
        Assert.False(store.HasUserFiles);

        // In our folder only our own file names are ignored.
        var stray = Path.Combine(Own, "qualquer");
        File.WriteAllText(stray, "x");
        Assert.True(store.HasUserFiles);
        File.Delete(stray);
        Directory.CreateDirectory(Path.Combine(Own, "sub"));
        Assert.False(store.HasUserFiles);
        File.WriteAllText(Path.Combine(Own, "sub", TestFileName.For(1)), "x");
        Assert.True(store.HasUserFiles);
        Directory.Delete(Path.Combine(Own, "sub"), true);

        // The exceptions hold at the root only.
        var nested = Directory.CreateDirectory(Path.Combine(_root, "vazia", "System Volume Information")).FullName;
        File.WriteAllText(Path.Combine(nested, "a"), "x");
        Assert.True(store.HasUserFiles);
        Directory.Delete(nested, true);
        Assert.False(store.HasUserFiles);

        var hidden = Path.Combine(_root, "vazia", "dentro", "oculto.sys");
        File.WriteAllText(hidden, "");
        File.SetAttributes(hidden, FileAttributes.Hidden | FileAttributes.System);
        Assert.True(store.HasUserFiles);
    }

    /// <summary>Explorer creates it by itself when it looks at an external hard drive.</summary>
    [Theory]
    [InlineData(@"$RECYCLE.BIN\S-1-5-21-1-2-3-1001\desktop.ini", false)]
    [InlineData(@"$Recycle.Bin\S-1-5-18\Desktop.ini", false)]
    [InlineData(@"$RECYCLE.BIN\desktop.ini", false)]
    [InlineData(@"$RECYCLE.BIN\S-1-5-21-1-2-3-1001\$RABC123.iso", true)] // a deleted file
    [InlineData(@"$RECYCLE.BIN\S-1-5-21-1-2-3-1001\$IABC123.iso", true)]
    [InlineData(@"$RECYCLE.BIN\S-1-5-21-1-2-3-1001\$RABC123.ini", true)] // a deleted desktop.ini
    [InlineData(@"$RECYCLE.BIN\S-1-5-21-1-2-3-1001\$RABC123\desktop.ini", true)] // a deleted folder
    [InlineData(@"$RECYCLE.BIN\$RABC123\desktop.ini", true)]
    [InlineData(@"$RECYCLE.BIN\S-1-5-21-1-2-3-1001\desktop.ini.bak", true)]
    [InlineData(@"desktop.ini", true)]
    [InlineData(@"jogos\desktop.ini", true)]
    [InlineData(@"jogos\$RECYCLE.BIN\S-1-5-18\desktop.ini", true)]
    [InlineData(@"_teste_ps2kit\$RECYCLE.BIN\desktop.ini", true)]
    public void Only_the_desktop_ini_of_the_recycle_bin_is_accepted(string file, bool counts)
    {
        var path = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        Assert.Equal(counts, Store().HasUserFiles);
        Store().DeleteAll();
        Assert.True(File.Exists(path)); // accepted is not "ours": never deleted
    }

    [Fact]
    public void Folder_that_cannot_be_read_counts_as_having_files() =>
        Assert.True(FolderTestStore.ForFolder(Path.Combine(_root, "nao-existe")).HasUserFiles);
}
