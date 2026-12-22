using System.IO.Compression;
using System.Text;
using PS2Kit.Core.Redump;

namespace PS2Kit.Core.Tests.Redump;

public sealed class RedumpStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-redump-store-" + Guid.NewGuid().ToString("N"));
    private string Store => Path.Combine(_dir, "dados", "redump");

    public RedumpStoreTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Put(string name, string text)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, text);
        return p;
    }

    [Fact]
    public void Load_without_a_list_is_null() => Assert.Null(new RedumpStore(Store).Load());

    [Fact]
    public void Import_then_load()
    {
        var store = new RedumpStore(Store);
        var imported = store.Import(Put("baixada.dat", RedumpListTests.Xml()));
        Assert.Equal(2, imported.Games);
        Assert.True(File.Exists(Path.Combine(Store, "ps2.dat")));
        var loaded = new RedumpStore(Store).Load();
        Assert.NotNull(loaded);
        Assert.Equal(RedumpVerdict.Known, loaded.Find(RedumpListTests.Md5A, 4_700_000_000).Verdict);
        Assert.Equal(imported.Version, loaded.Version);
    }

    [Fact]
    public void Import_of_a_zip_keeps_the_list_inside()
    {
        var zip = Path.Combine(_dir, "baixada.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var s = z.CreateEntry("lista.dat").Open()) s.Write(Encoding.UTF8.GetBytes(RedumpListTests.Xml()));
        var store = new RedumpStore(Store);
        store.Import(zip);
        Assert.Equal(2, store.Load()!.Games);
    }

    [Fact]
    public void A_bad_file_keeps_the_old_list()
    {
        var store = new RedumpStore(Store);
        store.Import(Put("boa.dat", RedumpListTests.Xml()));
        var before = File.ReadAllBytes(Path.Combine(Store, "ps2.dat"));
        Assert.Throws<RedumpListException>(() => store.Import(Put("ruim.dat", RedumpListTests.Xml(system: "Sega - Saturn"))));
        Assert.Throws<RedumpListException>(() => store.Import(Put("texto.dat", "nada")));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(Store, "ps2.dat")));
        Assert.Equal(2, store.Load()!.Games);
    }

    [Fact]
    public void A_zip_with_a_broken_entry_list_keeps_the_old_list()
    {
        var store = new RedumpStore(Store);
        store.Import(Put("boa.dat", RedumpListTests.Xml()));
        var zip = Path.Combine(_dir, "quebrada.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var s = z.CreateEntry("lista.dat").Open()) s.Write(Encoding.UTF8.GetBytes(RedumpListTests.Xml()));
        PS2Kit.Core.Tests.Packages.TestPackages.BreakZipEntryCount(zip);
        Assert.Throws<RedumpListException>(() => store.Import(zip));
        Assert.Equal(2, store.Load()!.Games);
        File.Delete(zip);
    }

    [Fact]
    public void A_broken_saved_list_says_to_choose_again()
    {
        Directory.CreateDirectory(Store);
        File.WriteAllText(Path.Combine(Store, "ps2.dat"), "<datafile>quebrado");
        var e = Assert.Throws<RedumpListException>(() => new RedumpStore(Store).Load());
        Assert.Equal("Não consegui ler a lista guardada. Baixe a lista de novo ou escolha o arquivo dela.", e.Message);
    }

    [Fact]
    public void No_part_file_is_left()
    {
        var store = new RedumpStore(Store);
        store.Import(Put("boa.dat", RedumpListTests.Xml()));
        Assert.Throws<RedumpListException>(() => store.Import(Put("ruim.dat", "nada")));
        Assert.Equal(new[] { "ps2.dat" }, Directory.GetFiles(Store).Select(f => Path.GetFileName(f)).ToArray());
    }

    [Fact]
    public void A_missing_file_says_so()
    {
        var store = new RedumpStore(Store);
        Assert.ThrowsAny<IOException>(() => store.Import(Path.Combine(_dir, "nao-existe.dat")));
        Assert.Null(store.Load());
    }
}
