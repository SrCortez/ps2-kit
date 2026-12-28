using PS2Kit.Core.Client;
using PS2Kit.Core.Games;
using PS2Kit.Core.Themes;
using static PS2Kit.Core.Tests.Themes.TestThemes;

namespace PS2Kit.Core.Tests.Themes;

public sealed class ThemePackageTests : ThemeTestBase
{
    private string ZipOf(string name, params (string, byte[])[] entries) => Zip(Path.Combine(Pc, name), entries);

    private static string[] Names(string path)
    {
        using var p = ThemePackage.Open(path);
        return p.Themes.Select(t => t.Name).ToArray();
    }

    private static string Refusal(string path) => Assert.Throws<StickEditException>(() => ThemePackage.Open(path).Dispose()).Message;

    [Theory]
    [InlineData("thm_Azul/conf_theme.cfg", "qualquer.zip", "Azul")]
    [InlineData("Temas/thm_Azul/conf_theme.cfg", "qualquer.zip", "Azul")]
    [InlineData("conf_theme.cfg", "thm_Azul.zip", "Azul")]
    [InlineData("conf_theme.cfg", "Azul.zip", "Azul")]
    [InlineData("THM_Azul/CONF_THEME.CFG", "x.zip", "Azul")]
    [InlineData("Azul/conf_theme.cfg", "x.zip", "Azul")]
    [InlineData("thm_GTA SA (BG)/conf_theme.cfg", "x.zip", "GTA SA (BG)")]
    [InlineData("thm_ Alternativo/conf_theme.cfg", "x.zip", "Alternativo")]
    public void Theme_is_found_wherever_it_sits_in_the_zip(string entry, string zip, string name)
    {
        using var p = ThemePackage.Open(ZipOf(zip, (entry, ConfigBytes)));
        var theme = Assert.Single(p.Themes);
        Assert.Equal(name, theme.Name);
        Assert.Equal("thm_" + name, theme.FolderName);
    }

    [Fact]
    public void Folder_itself_and_its_parent_both_work()
    {
        var dir = Folder(Pc, "thm_Azul");
        Assert.Equal(["Azul"], Names(dir));
        Assert.Equal(["Azul"], Names(Pc));
    }

    [Fact]
    public void Second_config_in_a_subfolder_is_the_same_theme() =>
        Assert.Equal(["Azul"], Names(ZipOf("x.zip", ("thm_Azul/sound/conf_theme.cfg", ConfigBytes), ("thm_Azul/conf_theme.cfg", ConfigBytes))));

    [Fact]
    public void Several_themes_are_listed_by_name() =>
        Assert.Equal(["Azul", "Verde"], Names(ZipOf("x.zip", ("thm_Verde/conf_theme.cfg", ConfigBytes), ("thm_Azul/conf_theme.cfg", ConfigBytes))));

    [Fact]
    public void Config_without_theme_lines_is_refused() =>
        Assert.Contains("não descreve um tema", Refusal(ZipOf("x.zip", ("thm_Azul/conf_theme.cfg", "olá=1\n"u8.ToArray()))));

    [Fact]
    public void Odd_bytes_and_lines_in_the_config_are_tolerated() =>
        Assert.Equal(["Azul"], Names(ZipOf("x.zip", ("thm_Azul/conf_theme.cfg", [0xFF, 0xE7, 10, .. ConfigBytes]))));

    [Fact]
    public void Zip_and_folder_without_theme_have_their_own_texts()
    {
        Assert.Contains("Este zip não é um tema do OPL", Refusal(ZipOf("x.zip", ("leia.txt", [1]))));
        Assert.Contains("Esta pasta não tem um tema do OPL", Refusal(Directory.CreateDirectory(Path.Combine(Pc, "vazia")).FullName));
    }

    [Fact]
    public void Package_inside_the_zip_is_named_in_the_text() => Assert.Contains("tema.rar", Refusal(ZipOf("x.zip", ("tema.rar", [1]))));

    [Fact]
    public void File_that_is_not_a_zip_is_refused()
    {
        var path = Path.Combine(Pc, "x.zip");
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        Assert.Contains("Não consegui abrir este zip", Refusal(path));
    }

    [Theory]
    [InlineData("../x.png")]
    [InlineData("a/../../x.png")]
    [InlineData("/x.png")]
    [InlineData("C:/x.png")]
    [InlineData("a:b.png")]
    [InlineData("..\\x.png")]
    public void Unsafe_entry_refuses_the_whole_zip(string entry) =>
        Assert.Contains("tentam sair da pasta", Refusal(ZipOf("x.zip", ("thm_Azul/conf_theme.cfg", ConfigBytes), (entry, [1]))));

    [Theory]
    [InlineData("CON.png")]
    [InlineData("aux/x.png")]
    [InlineData("x.png.")]
    [InlineData("a?b.png")]
    public void Names_windows_refuses_are_named(string entry) =>
        Assert.Contains("nome que o Windows não aceita", Refusal(ZipOf("x.zip", ("thm_Azul/conf_theme.cfg", ConfigBytes), ("thm_Azul/" + entry, [1]))));

    [Fact]
    public void Other_extensions_are_left_out_and_jpeg_is_flagged()
    {
        using var p = ThemePackage.Open(ZipOf("x.zip", ("thm_Azul/conf_theme.cfg", ConfigBytes), ("thm_Azul/a.psd", [1]), ("thm_Azul/b.exe", [1]), ("thm_Azul/c.jpg", [1])));
        var t = Assert.Single(p.Themes);
        Assert.Equal(["a.psd", "b.exe"], t.Skipped);
        Assert.True(t.HasJpeg);
        var to = Path.Combine(Temp, "saida");
        p.CopyTo(t, to, null, CancellationToken.None);
        Assert.Equal(["c.jpg", "conf_theme.cfg"], Directory.GetFiles(to).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Long_name_is_refused()
    {
        Assert.Single(Names(ZipOf("a.zip", ($"thm_{new string('a', 60)}/conf_theme.cfg", ConfigBytes))));
        Assert.Contains("longo demais", Refusal(ZipOf("b.zip", ($"thm_{new string('a', 61)}/conf_theme.cfg", ConfigBytes))));
    }

    [Fact]
    public void Files_and_subfolders_arrive_identical_and_only_of_the_chosen_theme()
    {
        var a = Folder(Pc, "thm_Azul", ("sound/boot.adp", 200_000), ("bg.png", 5000));
        Folder(Pc, "thm_Verde", ("bg.png", 10));
        using var p = ThemePackage.Open(Pc);
        var to = Path.Combine(Temp, "saida");
        var seen = new List<double>();
        p.CopyTo(p.Themes[0], to, new Direct(seen.Add), CancellationToken.None);
        foreach (var f in Directory.GetFiles(a, "*", SearchOption.AllDirectories))
            Assert.Equal(File.ReadAllBytes(f), File.ReadAllBytes(Path.Combine(to, Path.GetRelativePath(a, f))));
        Assert.Equal(3, Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length);
        Assert.Equal(1, seen[^1]);
        Assert.Equal(seen.Order(), seen);
    }

    [Fact]
    public void Repeated_names_keep_the_first()
    {
        using var p = ThemePackage.Open(ZipOf("x.zip", ("thm_Azul/conf_theme.cfg", ConfigBytes), ("thm_Azul/a.png", [1]), ("thm_Azul/A.PNG", [2])));
        var to = Path.Combine(Temp, "saida");
        p.CopyTo(p.Themes[0], to, null, CancellationToken.None);
        Assert.Equal([1], File.ReadAllBytes(Path.Combine(to, "a.png")));
    }

    [Fact]
    public void Limits_count_the_bytes_that_really_come_out()
    {
        var big = new byte[ThemePackage.MaxFileBytes + 1];
        using (var p = ThemePackage.Open(ZipOf("um.zip", ("thm_Azul/conf_theme.cfg", ConfigBytes), ("thm_Azul/a.png", big))))
            Assert.Contains("mais de 16 MB", Assert.Throws<StickEditException>(() => p.CopyTo(p.Themes[0], Path.Combine(Temp, "s1"), null, default)).Message);

        long total = 0;
        Assert.Throws<StickEditException>(() => ThemePackage.CopyCapped(new Endless(), Path.Combine(Temp, "fim.bin"), ref total, "Azul", _ => { }, default));
        Assert.True(total <= ThemePackage.MaxFileBytes + (1 << 20));
    }

    [Fact]
    public void Whole_theme_is_limited_too()
    {
        var part = new byte[15 * 1024 * 1024];
        var entries = Enumerable.Range(0, 5).Select(i => ($"thm_Azul/{i}.png", part)).Prepend(("thm_Azul/conf_theme.cfg", ConfigBytes)).ToArray();
        using var p = ThemePackage.Open(ZipOf("x.zip", entries));
        Assert.Contains("passa de 64 MB", Assert.Throws<StickEditException>(() => p.CopyTo(p.Themes[0], Path.Combine(Temp, "s"), null, default)).Message);
    }

    [Fact]
    public void More_than_1000_files_is_refused()
    {
        var entries = Enumerable.Range(0, 1001).Select(i => ($"thm_Azul/{i}.png", new byte[] { 1 })).Prepend(("thm_Azul/conf_theme.cfg", ConfigBytes)).ToArray();
        Assert.Contains("mais de 1.000 arquivos", Refusal(ZipOf("x.zip", entries)));
    }

    [Fact]
    public void Folder_links_are_not_followed()
    {
        var outside = Directory.CreateDirectory(Path.Combine(Temp, "fora")).FullName;
        Folder(outside, "thm_Fora");
        var choose = Directory.CreateDirectory(Path.Combine(Temp, "escolhida")).FullName;
        var link = Path.Combine(choose, "atalho");
        Junction.Create(link, outside);
        try { Assert.Contains("não tem um tema", Refusal(choose)); }
        finally { Directory.Delete(link); }   // only the link
    }

    private sealed class Direct(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    [Fact]
    public void A_theme_file_the_drive_did_not_keep_is_refused()
    {
        using var p = ThemePackage.Open(ZipOf("k.zip", ("thm_Azul/conf_theme.cfg", ConfigBytes), ("thm_Azul/a.png", [1, 2, 3])));
        PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = path => { var b = File.ReadAllBytes(path); b[0] ^= 0xFF; return new MemoryStream(b); };
        try
        {
            Assert.Throws<PS2Kit.Core.Copy.WriteNotKeptException>(() => p.CopyTo(p.Themes[0], Path.Combine(Temp, "naoguardou"), null, default));
        }
        finally { PS2Kit.Core.Copy.WrittenCheck.OpenForTest.Value = null; }
    }

    /// <summary>A file that never ends, whatever size it declared.</summary>
    private sealed class Endless : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => count;
        public override int Read(Span<byte> buffer) => buffer.Length;
    }
}

internal static class Junction
{
    public static void Create(string link, string target)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link));
    }
}
