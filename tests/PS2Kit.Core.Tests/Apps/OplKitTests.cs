using System.Text;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.Tests.Apps;

public class OplKitTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Stick => Path.Combine(_dir, "stick");
    private string Cache => Path.Combine(_dir, "cache");

    public OplKitTests() { Directory.CreateDirectory(Stick); Directory.CreateDirectory(Cache); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private AppPackage Pack(string id, params (string Name, byte[] Data)[] files)
    {
        var map = new Dictionary<string, string>();
        foreach (var (n, d) in files)
        {
            var path = Path.Combine(Cache, id + "-" + n);
            File.WriteAllBytes(path, d);
            map[n] = path;
        }
        return new AppPackage(id, "v", null, map, false);
    }

    private (AppPackage Opl, AppPackage Wl, AppPackage Lang) Packs() => (
        Pack("opl", ("OPNPS2LD.ELF", [0x7F, 0x45, 0x4C, 0x46, 1])),
        Pack("wlaunchelf", ("BOOT.ELF", [0x7F, 0x45, 0x4C, 0x46, 2])),
        Pack("opl-lang", ("lang_Portuguese_BR.lng", Encoding.UTF8.GetBytes("pt")), ("font_Portuguese_BR.ttf", [9, 9])));

    [Fact]
    public async Task A_program_in_spanish_puts_the_spanish_files_in_the_kit()
    {
        var (o, w, _) = Packs();
        var es = Pack("opl-lang-es", ("lang_Spanish.lng", Encoding.UTF8.GetBytes("es")), ("font_Spanish.ttf", [7]));
        await OplKit.WriteAsync(Stick, o, w, es, default, OplLanguage.Spanish);

        var opl = Path.Combine(Stick, "KIT-OPL", "OPL");
        Assert.Equal("es", File.ReadAllText(Path.Combine(opl, "lang_Spanish.lng")));
        Assert.Equal(new byte[] { 7 }, File.ReadAllBytes(Path.Combine(opl, "font_Spanish.ttf")));
        Assert.False(File.Exists(Path.Combine(opl, "lang_Portuguese_BR.lng")));
        Assert.True(OplKit.IsKit(Stick));

        // The Portuguese package does not carry them: refused before anything is written.
        var (_, _, pt) = Packs();
        Directory.Delete(Path.Combine(Stick, "KIT-OPL"), recursive: true);
        await Assert.ThrowsAsync<AppDownloadException>(() => OplKit.WriteAsync(Stick, o, w, pt, default, OplLanguage.Spanish));
        Assert.False(OplKit.Exists(Stick));
    }

    [Fact]
    public async Task A_kit_without_language_has_no_language_file_and_no_line_about_it()
    {
        var (o, w, _) = Packs();
        await OplKit.WriteAsync(Stick, o, w, null, default);

        var kit = Path.Combine(Stick, "KIT-OPL");
        Assert.True(OplKit.IsKit(Stick));
        Assert.Equal(["conf_apps.cfg"], Directory.GetFiles(Path.Combine(kit, "OPL")).Select(Path.GetFileName));
        var text = File.ReadAllText(Path.Combine(kit, "LEIA-ME-ATUALIZAR.txt"));
        Assert.DoesNotContain("Language", text);
        Assert.EndsWith("o OPL abre normalmente).\r\n", text);
    }

    [Fact]
    public async Task Kit_has_boot_opl_and_readme()
    {
        var (o, w, l) = Packs();
        Assert.False(OplKit.Exists(Stick));
        await OplKit.WriteAsync(Stick, o, w, l, default);

        var kit = Path.Combine(Stick, "KIT-OPL");
        Assert.True(OplKit.Exists(Stick));
        Assert.Equal(File.ReadAllBytes(o.Files["OPNPS2LD.ELF"]), File.ReadAllBytes(Path.Combine(kit, "BOOT", "BOOT.ELF")));
        Assert.Equal(File.ReadAllBytes(w.Files["BOOT.ELF"]), File.ReadAllBytes(Path.Combine(kit, "BOOT", "BOOT2.ELF")));
        Assert.Equal("pt", File.ReadAllText(Path.Combine(kit, "OPL", "lang_Portuguese_BR.lng")));
        Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(Path.Combine(kit, "OPL", "font_Portuguese_BR.ttf")));
        Assert.Equal("uLaunchelf=mc0:/BOOT/BOOT2.ELF\n", File.ReadAllText(Path.Combine(kit, "OPL", "conf_apps.cfg")));

        var readme = File.ReadAllBytes(Path.Combine(kit, "LEIA-ME-ATUALIZAR.txt"));
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, readme[..3]);
        var text = Encoding.UTF8.GetString(readme, 3, readme.Length - 3);
        Assert.StartsWith("Como atualizar o OPL do memory card\r\n1. Ligue o PS2 com este pendrive e abra o wLaunchELF.\r\n", text);
        Assert.Contains("2. Entre em mass:/KIT-OPL/.\r\n", text);
        Assert.Contains("Atenção: copiar a pasta OPL troca o conf_apps.cfg do memory card (a lista de apps do OPL).\r\n", text);
        Assert.Contains("Em console com chip (Matrix e parecidos), o OPL continua abrindo como antes", text);
        Assert.Contains("no OPL, vá à lista de apps e escolha uLaunchelf.", text);
        Assert.EndsWith("Para o OPL em português: no OPL, vá em Configurações de Tela (Display Settings) > Idioma (Language).\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.Empty(Directory.GetFiles(kit, "*.part", SearchOption.AllDirectories));
        Assert.Equal("KIT-OPL", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Stick))));
    }

    [Fact]
    public async Task Kit_replaces_the_old_one()
    {
        var kit = Path.Combine(Stick, "KIT-OPL");
        Directory.CreateDirectory(kit);
        File.WriteAllText(Path.Combine(kit, "velho.txt"), "x");
        var (o, w, l) = Packs();
        await OplKit.WriteAsync(Stick, o, w, l, default);
        Assert.False(File.Exists(Path.Combine(kit, "velho.txt")));
        Assert.True(File.Exists(Path.Combine(kit, "BOOT", "BOOT.ELF")));
    }

    [Fact]
    public async Task Kit_with_missing_root_writes_nothing()
    {
        var gone = Path.Combine(_dir, "sumiu");
        var (o, w, l) = Packs();
        var e = await Assert.ThrowsAsync<StickEditException>(() => OplKit.WriteAsync(gone, o, w, l, default));
        Assert.Equal(StickGameEdits.StickMissingText, e.Message);
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public async Task Incomplete_package_keeps_the_old_kit()
    {
        var kit = Path.Combine(Stick, "KIT-OPL");
        Directory.CreateDirectory(kit);
        File.WriteAllText(Path.Combine(kit, "velho.txt"), "x");
        var (o, w, _) = Packs();
        var bad = Pack("opl-lang", ("lang_Portuguese_BR.lng", [1]));
        await Assert.ThrowsAsync<AppDownloadException>(() => OplKit.WriteAsync(Stick, o, w, bad, default));
        Assert.True(File.Exists(Path.Combine(kit, "velho.txt")));
    }

    [Fact]
    public async Task Swap_failure_keeps_the_old_kit_and_explains()
    {
        var kit = Path.Combine(Stick, "KIT-OPL");
        Directory.CreateDirectory(kit);
        var old = Path.Combine(kit, "velho.txt");
        File.WriteAllText(old, "x");
        var (o, w, l) = Packs();
        using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var e = await Assert.ThrowsAsync<StickEditException>(() => OplKit.WriteAsync(Stick, o, w, l, default));
            Assert.Contains("Feche as janelas", e.Message);
        }
        Assert.Equal("x", File.ReadAllText(old));
        Assert.False(Directory.Exists(Path.Combine(kit, "BOOT")));
        Assert.Equal("KIT-OPL", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Stick))));
    }

    [Fact]
    public async Task Leftovers_of_a_broken_run_are_swept()
    {
        var novo = Path.Combine(Stick, "KIT-OPL.novo-abc");
        var velho = Path.Combine(Stick, "KIT-OPL.velho-def");
        Directory.CreateDirectory(novo);
        Directory.CreateDirectory(velho);
        File.WriteAllText(Path.Combine(velho, "a.txt"), "x");
        var (o, w, l) = Packs();
        await OplKit.WriteAsync(Stick, o, w, l, default);
        Assert.Equal("KIT-OPL", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(Stick))));
    }
}
