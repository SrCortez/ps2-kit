using System.IO.Compression;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Packages;
using PS2Kit.Core.Tests.Games;

namespace PS2Kit.Core.Tests.Packages;

public sealed class IsoPackageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-pkg-" + Guid.NewGuid().ToString("N"));

    public IsoPackageTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private byte[] Ps2Iso(string code = "SLUS_203.12") => File.ReadAllBytes(GameSourceTests.MakeIso(Path.Combine(_dir, "iso"), code));

    private static byte[] Random(int size, int seed = 3)
    {
        var d = new byte[size];
        new Random(seed).NextBytes(d);
        return d;
    }

    private string Make(string format, params (string Entry, byte[] Data)[] entries) => format == "zip"
        ? TestPackages.Zip(_dir, "jogo.zip", CompressionLevel.Fastest, entries)
        : TestPackages.SevenZip(_dir, "jogo.7z", entries);

    private static byte[] ReadAll(string path)
    {
        using var s = IsoPackage.Open(path);
        var all = new byte[s.Length];
        s.ReadExactly(all);
        Assert.Equal(0, s.Read(new byte[1], 0, 1));
        return all;
    }

    private static PackageException Problem(string path, bool readToTheEnd = false) => Assert.Throws<PackageException>(() =>
    {
        if (readToTheEnd) ReadAll(path);
        else IsoPackage.Open(path).Dispose();
    });

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void The_iso_comes_out_identical(string format)
    {
        var iso = Ps2Iso();
        Assert.Equal(iso, ReadAll(Make(format, ("jogo.iso", iso))));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void The_iso_may_be_in_a_folder_and_in_upper_case(string format)
    {
        var iso = Ps2Iso();
        Assert.Equal(iso, ReadAll(Make(format, ("Pasta/Sub/JOGO.ISO", iso))));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void Other_files_beside_the_iso_do_not_matter(string format)
    {
        var iso = Ps2Iso();
        var path = Make(format, ("leia-me.txt", "oi"u8.ToArray()), ("capa.jpg", Random(5000)), ("jogo.iso", iso), ("vazio.iso", []));
        Assert.Equal(iso, ReadAll(path));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void Mac_leftovers_do_not_count(string format)
    {
        var iso = Ps2Iso();
        var path = Make(format, ("__MACOSX/._jogo.iso", Random(4096)), ("jogo.iso", iso));
        Assert.Equal(iso, ReadAll(path));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void Without_an_iso_it_says_so(string format)
    {
        var e = Problem(Make(format, ("leia-me.txt", "oi"u8.ToArray())));
        Assert.Equal(PackageProblem.NoIso, e.Problem);
        Assert.Equal("Este pacote não tem nenhuma ISO dentro. Confira se é o arquivo certo.", e.Message);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void With_only_bin_and_cue_it_says_to_extract(string format)
    {
        var e = Problem(Make(format, ("jogo.cue", "FILE \"jogo.bin\" BINARY"u8.ToArray()), ("jogo.bin", Random(2352 * 4))));
        Assert.Equal(PackageProblem.OtherFormat, e.Problem);
        Assert.Equal("Este pacote tem um jogo, mas não em .iso. Extraia o pacote numa pasta e escolha o arquivo de dentro. " +
                     "Se for jogo de PS1, use a tela Atualizar pendrive.", e.Message);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void Two_isos_are_counted(string format)
    {
        var e = Problem(Make(format, ("a.iso", Random(4096)), ("b/b.iso", Random(4096, 4))));
        Assert.Equal(PackageProblem.SeveralIsos, e.Problem);
        Assert.Equal("Este pacote tem 2 ISOs, e o PS2 Kit só lê pacote com uma. Extraia o pacote numa pasta e escolha a pasta.", e.Message);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void A_package_cut_in_half_is_damaged(string format)
    {
        var path = Make(format, ("jogo.iso", Random(64 * 1024)));
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);
        var e = Assert.Throws<PackageException>(() => ReadAll(path));
        Assert.Equal(PackageProblem.Damaged, e.Problem);
        Assert.Equal("Este pacote está danificado ou incompleto. Copie-o de novo da origem e tente outra vez.", e.Message);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void A_size_that_is_not_of_a_disc_is_refused(string format)
    {
        var e = Problem(Make(format, ("jogo.iso", Random(5000))));
        Assert.Equal(PackageProblem.BadImageSize, e.Problem);
        Assert.Equal("A ISO dentro deste pacote não tem um tamanho de disco de PS2. Confira se é o arquivo certo.", e.Message);
    }

    [Fact]
    public void A_zip_with_a_password_says_so()
    {
        var path = Make("zip", ("jogo.iso", Random(8192)));
        TestPackages.MarkZipEncrypted(path);
        var e = Problem(path);
        Assert.Equal(PackageProblem.Password, e.Problem);
        Assert.Equal("Este pacote tem senha. Extraia-o com a senha e escolha a ISO.", e.Message);
    }

    [Fact]
    public void A_flipped_byte_is_found()
    {
        var data = Random(40 * 2048);
        var path = TestPackages.Zip(_dir, "jogo.zip", CompressionLevel.NoCompression, ("jogo.iso", data));
        var bytes = File.ReadAllBytes(path);
        int at = bytes.AsSpan().IndexOf(data.AsSpan(30_000, 64));
        Assert.True(at > 0);
        bytes[at + 10] ^= 0x55;
        File.WriteAllBytes(path, bytes);

        // The first bytes still read fine; only the full pass is checked.
        using (var s = IsoPackage.Open(path)) s.ReadExactly(new byte[1000]);
        var e = Assert.Throws<PackageException>(() => ReadAll(path));
        Assert.Equal(PackageProblem.Damaged, e.Problem);
    }

    [Fact]
    public void A_stored_entry_works()
    {
        var iso = Ps2Iso();
        Assert.Equal(iso, ReadAll(TestPackages.Zip(_dir, "jogo.zip", CompressionLevel.NoCompression, ("jogo.iso", iso))));
    }

    [Fact]
    public void A_7z_with_files_before_the_iso()
    {
        var iso = Ps2Iso();
        var path = TestPackages.SevenZip(_dir, "jogo.7z", ("a/antes.bin", Random(300_000)), ("b.txt", Random(70_000, 5)), ("z/jogo.iso", iso));
        Assert.Equal(iso, ReadAll(path));
        Assert.Equal("SLUS_203.12", DiscInspector.Inspect(path).Code.Value);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void An_entry_name_with_dotdot_writes_nothing(string format)
    {
        var iso = Ps2Iso();
        var inner = Path.Combine(_dir, "dentro");
        Directory.CreateDirectory(inner);
        var path = format == "zip"
            ? TestPackages.Zip(inner, "jogo.zip", CompressionLevel.Fastest, ("../../fora.iso", iso))
            : TestPackages.SevenZip(inner, "jogo.7z", ("../../fora.iso", iso));
        var before = Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Order().ToList();
        Assert.Equal(iso, ReadAll(path));
        Assert.Equal(before, Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Order().ToList());
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_dir)!, "fora.iso")));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void Dispose_lets_the_package_be_deleted(string format)
    {
        var path = Make(format, ("jogo.iso", Ps2Iso()));
        using (var s = IsoPackage.Open(path)) s.ReadExactly(new byte[10]);
        File.Delete(path);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void A_bad_package_is_closed(string format)
    {
        var path = Make(format, ("a.iso", Random(4096)), ("b.iso", Random(4096, 2)));
        Assert.Throws<PackageException>(() => IsoPackage.Open(path));
        File.Delete(path);   // nothing kept the file open
    }

    [Fact]
    public void A_zip_with_a_broken_entry_list_is_damaged()
    {
        var path = Make("zip", ("jogo.iso", Ps2Iso()));
        TestPackages.BreakZipEntryCount(path);
        var e = Assert.Throws<PackageException>(() => IsoPackage.Open(path));
        Assert.Equal(PackageProblem.Damaged, e.Problem);
        File.Delete(path); // released
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void A_cancelled_token_stops_the_reading(string format)
    {
        var path = Make(format, ("jogo.iso", Ps2Iso()));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => DiscInspector.Inspect(path, cts.Token));
        File.Delete(path);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void A_package_problem_becomes_an_iso_problem_with_its_text(string format)
    {
        var path = Make(format, ("leia-me.txt", "oi"u8.ToArray()));
        var e = Assert.Throws<InvalidIsoException>(() => DiscInspector.Inspect(path));
        Assert.Equal(PackageException.TextOf(PackageProblem.NoIso), e.Message);
        Assert.Equal(PackageProblem.NoIso, Assert.IsType<PackageException>(e.InnerException).Problem);
    }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public void The_kind_and_the_sizes_are_those_of_a_package(string format)
    {
        var iso = Ps2Iso();
        var path = Make(format, ("jogo.iso", iso));
        Assert.Equal(SourceKind.Package, GameSource.KindOf(path));
        Assert.True(GameSource.IsWrapped(SourceKind.Package));
        Assert.Equal(iso.Length, GameHasher.IsoLength(path));
        var disc = DiscInspector.Inspect(path);
        Assert.Equal(SourceKind.Package, disc.Source);
        Assert.Equal(iso.Length, disc.SizeBytes);
    }
}

[CollectionDefinition(nameof(TempFolderCollection), DisableParallelization = true)]
public sealed class TempFolderCollection;

/// <summary>Changes TMP and TEMP for the whole process: runs alone.</summary>
[Collection(nameof(TempFolderCollection))]
public sealed class IsoPackageWritesNothingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-pkg-tmp-" + Guid.NewGuid().ToString("N"));

    public IsoPackageWritesNothingTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Theory]
    [InlineData("zip")]
    [InlineData("7z")]
    public async Task Reading_a_package_creates_no_file(string format)
    {
        var iso = File.ReadAllBytes(GameSourceTests.MakeIso(Path.Combine(_dir, "iso"), "SLUS_203.12"));
        var pkgDir = Path.Combine(_dir, "pacote");
        var path = format == "zip"
            ? TestPackages.Zip(pkgDir, "jogo.zip", CompressionLevel.Optimal, ("jogo.iso", iso))
            : TestPackages.SevenZip(pkgDir, "jogo.7z", ("jogo.iso", iso));
        var temp = Path.Combine(_dir, "temp");
        Directory.CreateDirectory(temp);

        string? oldTmp = Environment.GetEnvironmentVariable("TMP"), oldTemp = Environment.GetEnvironmentVariable("TEMP");
        Environment.SetEnvironmentVariable("TMP", temp);
        Environment.SetEnvironmentVariable("TEMP", temp);
        try
        {
            var before = Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Order().ToList();
            DiscInspector.Inspect(path);
            await GameHasher.Md5Async([path], null, CancellationToken.None);
            Assert.Equal(before, Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Order().ToList());
        }
        finally
        {
            Environment.SetEnvironmentVariable("TMP", oldTmp);
            Environment.SetEnvironmentVariable("TEMP", oldTemp);
        }
    }
}
