using System.IO.Compression;
using System.Text;
using PS2Kit.Core.Apps;

namespace PS2Kit.Core.Tests.Apps;

public class AppArchiveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    public AppArchiveTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string MakeZip(string name, params (string Entry, byte[] Data)[] entries)
    {
        var path = Path.Combine(_dir, name);
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (entry, data) in entries)
        {
            using var s = zip.CreateEntry(entry).Open();
            s.Write(data);
        }
        return path;
    }

    private static byte[] T(string s) => Encoding.UTF8.GetBytes(s);

    private string Sample7z()
    {
        var path = Path.Combine(_dir, "langs-sample.7z");
        using var r = typeof(AppArchiveTests).Assembly.GetManifestResourceStream("apps/langs-sample.7z")!;
        using var f = File.Create(path);
        r.CopyTo(f);
        return path;
    }

    private static int FileCount(string dir) => Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length : 0;

    [Fact]
    public void Zip_extracts_only_the_named_files()
    {
        var zip = MakeZip("cd.zip",
            ("CheatDevicePS2-v1.7.5/cheatdevice.elf", T("elf")), ("CheatDevicePS2-v1.7.5/CheatDatabase.zip", T("db")),
            ("CheatDevicePS2-v1.7.5/CheatDevicePS2.ini", T("ini")), ("CheatDevicePS2-v1.7.5/LICENSE", T("l")),
            ("CheatDevicePS2-v1.7.5/README.md", T("r")));
        var dest = Path.Combine(_dir, "out");
        AppArchive.Extract(zip, ["cheatdevice.elf", "CheatDatabase.zip", "CheatDevicePS2.ini"], dest, "Cheat Device");
        Assert.Equal(["CheatDatabase.zip", "CheatDevicePS2.ini", "cheatdevice.elf"],
            Directory.GetFiles(dest).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("ini", File.ReadAllText(Path.Combine(dest, "CheatDevicePS2.ini")));
    }

    [Fact]
    public void A_zip_with_a_broken_entry_list_is_refused_and_released()
    {
        var zip = MakeZip("quebrado.zip", ("BOOT.ELF", T("elf")));
        PS2Kit.Core.Tests.Packages.TestPackages.BreakZipEntryCount(zip);
        var dest = Path.Combine(_dir, "out");
        Assert.Throws<AppDownloadException>(() => AppArchive.Extract(zip, ["BOOT.ELF"], dest, "wLaunchELF"));
        File.Delete(zip); // the archive was closed
        Assert.Equal(0, FileCount(dest));
    }

    [Fact]
    public void Seven_zip_inner_zip_gives_the_portuguese_files()
    {
        var dest = Path.Combine(_dir, "out");
        var inner = AppArchive.ExtractSingle(Sample7z(), ".zip", dest);
        Assert.EndsWith(".zip", inner);
        AppArchive.Extract(inner, ["lang_Portuguese_BR.lng", "font_Portuguese_BR.ttf"], dest, "Português");
        Assert.Contains("pt-BR", File.ReadAllText(Path.Combine(dest, "lang_Portuguese_BR.lng")));
        Assert.Contains("fonte", File.ReadAllText(Path.Combine(dest, "font_Portuguese_BR.ttf")));
        Assert.False(File.Exists(Path.Combine(dest, "lang_French.lng")));
    }

    [Fact]
    public void Extract_single_messages_use_the_given_title()
    {
        var e = Assert.Throws<AppDownloadException>(() =>
            AppArchive.ExtractSingle(Sample7z(), ".nada", Path.Combine(_dir, "out"), "Open PS2 Loader"));
        Assert.Contains("Open PS2 Loader", e.Message);
        Assert.DoesNotContain("app", e.Message.Replace("Loader", ""));
    }

    [Fact]
    public void Seven_zip_names_are_matched_by_file_name_only()
    {
        var dest = Path.Combine(_dir, "out");
        var e = Assert.Throws<AppDownloadException>(() => AppArchive.Extract(Sample7z(), ["lang_Portuguese_BR.lng"], dest, "Português"));
        Assert.Contains("não traz lang_Portuguese_BR.lng", e.Message);
        AppArchive.Extract(Sample7z(), ["LANGS-TESTE.ZIP"], dest, "Português");
        Assert.True(File.Exists(Path.Combine(dest, "LANGS-TESTE.ZIP")));
    }

    [Fact]
    public void Traversal_names_land_only_in_the_cache_folder()
    {
        var zip = MakeZip("bad.zip", ("..\\..\\OPNPS2LD.ELF", T("x")));
        var dest = Path.Combine(_dir, "a", "b", "out");
        AppArchive.Extract(zip, ["OPNPS2LD.ELF"], dest, "OPL");
        Assert.True(File.Exists(Path.Combine(dest, "OPNPS2LD.ELF")));
        Assert.False(File.Exists(Path.Combine(_dir, "a", "OPNPS2LD.ELF")));
        Assert.False(File.Exists(Path.Combine(_dir, "OPNPS2LD.ELF")));
        Assert.Single(Directory.GetFiles(_dir, "OPNPS2LD.ELF", SearchOption.AllDirectories));
    }

    /// <summary>A drive letter this computer does not have, so a regression fails without writing anywhere.</summary>
    private static char FreeDriveLetter()
    {
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        return "ZYXWVUTSRQPONMLKJIHGFED".First(c => !used.Contains(c));
    }

    [Fact]
    public void Extract_single_never_uses_the_name_that_comes_in_the_package()
    {
        // "X:nome.zip" is a rooted path for Path.Combine: with the package's name it would land on another drive.
        var drive = FreeDriveLetter();
        var names = new[] { drive + ":nome.zip", "..\\..\\fora.zip", "../../fora.zip", "CON.zip", "pasta/" + drive + ":fluxo.zip" };
        for (var i = 0; i < names.Length; i++)
        {
            var outer = MakeZip($"outer{i}.zip", (names[i], T("conteudo")));
            var dest = Path.Combine(_dir, "single" + i);
            var inner = AppArchive.ExtractSingle(outer, ".zip", dest);
            Assert.Equal(Path.Combine(dest, "interno.zip"), inner);
            Assert.Equal("conteudo", File.ReadAllText(inner));
            Assert.Equal([inner], Directory.GetFiles(dest, "*", SearchOption.AllDirectories));
        }
        Assert.Empty(Directory.GetFiles(_dir, "fora.zip", SearchOption.AllDirectories));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_dir)!, "fora.zip")));
    }

    [Fact]
    public void Entry_over_the_cap_is_refused()
    {
        var zip = MakeZip("big.zip", ("a/BOOT.ELF", new byte[2048]));
        var dest = Path.Combine(_dir, "out");
        var e = Assert.Throws<AppDownloadException>(() => AppArchive.Extract(zip, ["BOOT.ELF"], dest, "wLaunchELF", 1024));
        Assert.Equal("BOOT.ELF dentro do pacote do wLaunchELF passa de 64 MB e não foi usado. Tente de novo mais tarde.", e.Message);
        Assert.Equal(0, FileCount(dest));
    }

    [Fact]
    public void Missing_and_repeated_names_are_refused()
    {
        var zip = MakeZip("m.zip", ("a/x.txt", T("1")), ("b/x.txt", T("2")), ("c/y.txt", T("3")));
        var dest = Path.Combine(_dir, "out");
        var missing = Assert.Throws<AppDownloadException>(() => AppArchive.Extract(zip, ["y.txt", "z.txt"], dest, "App"));
        Assert.Equal("O pacote do App não traz z.txt. Tente de novo mais tarde.", missing.Message);
        var twice = Assert.Throws<AppDownloadException>(() => AppArchive.Extract(zip, ["X.TXT"], dest, "App"));
        Assert.Equal("O pacote do App tem X.TXT repetido e não foi usado. Tente de novo mais tarde.", twice.Message);
        Assert.Equal(0, FileCount(dest));
    }

    [Fact]
    public void Elf_header_is_checked()
    {
        var good = Path.Combine(_dir, "g.elf");
        var bad = Path.Combine(_dir, "b.elf");
        File.WriteAllBytes(good, [0x7F, 0x45, 0x4C, 0x46, 1, 1]);
        File.WriteAllBytes(bad, T("MZ programa do windows"));
        Assert.True(AppArchive.IsElf(good));
        Assert.False(AppArchive.IsElf(bad));
        Assert.False(AppArchive.IsElf(Path.Combine(_dir, "nao-existe.elf")));
    }

    // ---- names with a folder ("config/a.toml"): the destination comes from the recipe, never from the package

    [Fact]
    public void Zip_extracts_a_path_into_its_folder()
    {
        var zip = MakeZip("n.7z.zip", ("config/a.toml", T("toml")), ("neutrino.elf", T("elf")), ("README.md", T("r")));
        var dest = Path.Combine(_dir, "out");
        AppArchive.Extract(zip, ["neutrino.elf", "config/a.toml"], dest, "Neutrino");
        Assert.Equal("toml", File.ReadAllText(Path.Combine(dest, "config", "a.toml")));
        Assert.Equal("elf", File.ReadAllText(Path.Combine(dest, "neutrino.elf")));
        Assert.Equal(2, FileCount(dest));
    }

    [Fact]
    public void Zip_accepts_one_wrapping_folder()
    {
        var zip = MakeZip("w.zip", ("pacote/config/a.toml", T("toml")));
        var dest = Path.Combine(_dir, "out");
        AppArchive.Extract(zip, ["config/a.toml"], dest, "Neutrino");
        Assert.Equal("toml", File.ReadAllText(Path.Combine(dest, "config", "a.toml")));
        Assert.False(Directory.Exists(Path.Combine(dest, "pacote")));
    }

    [Fact]
    public void A_path_does_not_match_a_longer_folder_name()
    {
        var zip = MakeZip("l.zip", ("meuconfig/a.toml", T("toml")));
        var dest = Path.Combine(_dir, "out");
        var e = Assert.Throws<AppDownloadException>(() => AppArchive.Extract(zip, ["config/a.toml"], dest, "Neutrino"));
        Assert.Equal("O pacote do Neutrino não traz config/a.toml. Tente de novo mais tarde.", e.Message);
        Assert.Equal(0, FileCount(dest));
    }

    [Fact]
    public void The_same_name_in_two_folders_is_told_apart_by_the_path()
    {
        var zip = MakeZip("t.zip", ("config/x.dat", T("c")), ("modules/x.dat", T("m")));
        var dest = Path.Combine(_dir, "out");
        AppArchive.Extract(zip, ["config/x.dat", "modules/x.dat"], dest, "Neutrino");
        Assert.Equal("c", File.ReadAllText(Path.Combine(dest, "config", "x.dat")));
        Assert.Equal("m", File.ReadAllText(Path.Combine(dest, "modules", "x.dat")));
    }

    [Fact]
    public void A_path_found_twice_is_refused()
    {
        var zip = MakeZip("d.zip", ("config/a.toml", T("1")), ("copia/config/a.toml", T("2")));
        var dest = Path.Combine(_dir, "out");
        var e = Assert.Throws<AppDownloadException>(() => AppArchive.Extract(zip, ["config/a.toml"], dest, "Neutrino"));
        Assert.Equal("O pacote do Neutrino tem config/a.toml repetido e não foi usado. Tente de novo mais tarde.", e.Message);
        Assert.Equal(0, FileCount(dest));
    }

    [Fact]
    public void A_path_is_matched_without_regard_to_case()
    {
        var zip = MakeZip("c.zip", ("Config/A.toml", T("toml")));
        var dest = Path.Combine(_dir, "out");
        AppArchive.Extract(zip, ["config/a.toml"], dest, "Neutrino");
        Assert.Equal("toml", File.ReadAllText(Path.Combine(dest, "config", "a.toml")));   // the recipe's spelling, not the package's
        Assert.Equal(["a.toml"], Directory.GetFiles(Path.Combine(dest, "config")).Select(f => Path.GetFileName(f)!).ToArray());
    }

    [Fact]
    public void Entry_with_dotdot_never_leaves_the_folder()
    {
        var zip = MakeZip("dd.zip", ("../../fora.elf", T("fora")), ("neutrino.elf", T("elf")), ("../config/a.toml", T("toml")));
        var dest = Path.Combine(_dir, "a", "b", "out");
        AppArchive.Extract(zip, ["neutrino.elf", "config/a.toml"], dest, "Neutrino");
        Assert.Equal("toml", File.ReadAllText(Path.Combine(dest, "config", "a.toml")));
        Assert.Equal(2, FileCount(dest));
        Assert.Empty(Directory.GetFiles(_dir, "fora.elf", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Path.Combine(_dir, "a", "b", "config")));
        Assert.Equal(2, FileCount(Path.Combine(_dir, "a")));
    }

    [Fact]
    public void Entry_with_backslashes_matches_the_path()
    {
        var zip = MakeZip("bs.zip", ("config\\a.toml", T("toml")));
        var dest = Path.Combine(_dir, "out");
        AppArchive.Extract(zip, ["config/a.toml"], dest, "Neutrino");
        Assert.Equal("toml", File.ReadAllText(Path.Combine(dest, "config", "a.toml")));
    }

    [Fact]
    public void A_name_without_a_folder_still_matches_in_any_folder()
    {
        // The recipes of before (Cheat Device, the OPL language pack): only the last name counts.
        var zip = MakeZip("any.zip", ("um/dois/cheatdevice.elf", T("elf")));
        var dest = Path.Combine(_dir, "out");
        AppArchive.Extract(zip, ["cheatdevice.elf"], dest, "Cheat Device");
        Assert.Equal(["cheatdevice.elf"], Directory.GetFiles(dest, "*", SearchOption.AllDirectories).Select(f => Path.GetFileName(f)!).ToArray());
    }

    [Fact]
    public void A_failure_in_the_middle_leaves_no_file()
    {
        // The second file cannot be written (a folder of that name is in the way): the first one and the folder made for it go away.
        var zip = MakeZip("f.zip", ("config/a.toml", T("ok")), ("modules/b.irx", T("irx")));
        var dest = Path.Combine(_dir, "out");
        Directory.CreateDirectory(Path.Combine(dest, "modules", "b.irx"));
        Assert.ThrowsAny<Exception>(() => AppArchive.Extract(zip, ["config/a.toml", "modules/b.irx"], dest, "Neutrino"));
        Assert.Equal(0, FileCount(dest));
        Assert.Equal([Path.Combine(dest, "modules")], Directory.GetDirectories(dest));
    }

    [Theory]
    [InlineData("../fora.elf")]
    [InlineData("a/b/c.toml")]
    [InlineData("C:/fora.elf")]
    public void A_bad_name_in_the_recipe_is_refused_before_anything_is_read(string name)
    {
        var zip = MakeZip("r.zip", ("fora.elf", T("x")), ("a/b/c.toml", T("y")));
        var dest = Path.Combine(_dir, "out");
        var e = Assert.Throws<InvalidOperationException>(() => AppArchive.Extract(zip, [name], dest, "Neutrino"));
        Assert.Equal("A receita de Neutrino está errada: reinstale o PS2 Kit.", e.Message);
        Assert.Equal(0, FileCount(_dir) - 1);   // only the zip itself
    }
}
