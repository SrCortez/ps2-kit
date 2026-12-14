using PS2Kit.Core.Client;
using PS2Kit.Core.Games;
using PS2Kit.Core.Themes;
using static PS2Kit.Core.Tests.Themes.TestThemes;

namespace PS2Kit.Core.Tests.Themes;

public sealed class StickThemesTests : ThemeTestBase
{
    private static readonly DateOnly Day = new(2026, 12, 14);
    private string Thm => Path.Combine(Stick, "THM");
    private string Kept => Path.Combine(Stick, StickThemes.KeptFolder);

    private void Install(string from, bool replace = false, CancellationToken ct = default, Func<string, long>? free = null, IProgress<double>? progress = null)
    {
        using var p = ThemePackage.Open(from);
        StickThemes.Install(Stick, p, p.Themes[0], replace, progress, ct, free ?? (_ => 1L << 30), Day);
    }

    private static string Text(Action act) => Assert.Throws<StickEditException>(act).Message;
    private bool NoLeftover => !Directory.Exists(Path.Combine(Thm, StickThemes.NewFolder));

    [Fact]
    public void Theme_lands_in_THM_with_its_folders()
    {
        Install(Folder(Pc, "Azul", ("sound/a.adp", 10)));
        Install(Zip(Path.Combine(Pc, "z.zip"), ("pasta/thm_Verde/conf_theme.cfg", ConfigBytes), ("pasta/thm_Verde/esrb/e.png", [1])));
        Assert.True(File.Exists(Path.Combine(Thm, "thm_Azul", "sound", "a.adp")));
        Assert.True(File.Exists(Path.Combine(Thm, "thm_Verde", "esrb", "e.png")));
        Assert.True(NoLeftover);
        Assert.Equal([("Azul", ThemeState.Ready), ("Verde", ThemeState.Ready)], StickThemes.Read(Stick).Select(t => (t.Name, t.State)));
    }

    [Fact]
    public void Same_name_without_replace_changes_nothing()
    {
        Install(Folder(Pc, "thm_Azul", ("a.png", 10)));
        Assert.Contains("já está no pendrive", Text(() => Install(Folder(Path.Combine(Pc, "outro"), "thm_AZUL", ("b.png", 10)))));
        Assert.True(File.Exists(Path.Combine(Thm, "thm_Azul", "a.png")));
        Assert.False(Directory.Exists(Kept));
    }

    [Fact]
    public void Replace_keeps_the_old_one_aside_and_never_over_another()
    {
        var one = Folder(Pc, "thm_Azul", ("a.png", 10));
        var two = Folder(Path.Combine(Pc, "outro"), "thm_Azul", ("b.png", 10));
        Install(one);
        Install(two, replace: true);
        Install(one, replace: true);
        Assert.True(File.Exists(Path.Combine(Thm, "thm_Azul", "a.png")));
        Assert.False(File.Exists(Path.Combine(Thm, "thm_Azul", "b.png")));
        Assert.True(File.Exists(Path.Combine(Kept, "thm_Azul 2026-12-14", "a.png")));
        Assert.True(File.Exists(Path.Combine(Kept, "thm_Azul 2026-12-14 (2)", "b.png")));
    }

    [Fact]
    public void Failed_copy_or_cancel_leaves_the_old_theme()
    {
        Install(Folder(Pc, "thm_Azul", ("a.png", 10)));
        var big = Folder(Path.Combine(Pc, "grande"), "thm_Azul", ("x.png", (int)ThemePackage.MaxFileBytes + 1));
        Text(() => Install(big, replace: true));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Install(Folder(Path.Combine(Pc, "b"), "thm_Azul"), replace: true, cts.Token));
        Assert.True(File.Exists(Path.Combine(Thm, "thm_Azul", "a.png")));
        Assert.True(NoLeftover);
        Assert.False(Directory.Exists(Kept));
    }

    [Fact]
    public void Failed_swap_puts_the_old_theme_back()
    {
        Install(Folder(Pc, "thm_Azul", ("a.png", 10)));
        FileStream? held = null;
        try
        {
            // The last report comes after the copy and before the swap: a file open in the new folder stops the renaming.
            var hold = new Act(f => { if (f >= 1) held ??= new FileStream(Path.Combine(Thm, StickThemes.NewFolder, "conf_theme.cfg"), FileMode.Open, FileAccess.Read, FileShare.Read); });
            Assert.Contains("nada mudou", Text(() => Install(Folder(Path.Combine(Pc, "b"), "thm_Azul", ("b.png", 10)), replace: true, progress: hold)));
            Assert.NotNull(held);
        }
        finally { held?.Dispose(); }
        Assert.True(File.Exists(Path.Combine(Thm, "thm_Azul", "a.png")));
        Assert.False(Directory.Exists(Path.Combine(Kept, "thm_Azul 2026-12-14")));
    }

    [Fact]
    public void Leftover_of_a_killed_run_is_not_listed_and_is_cleaned()
    {
        Directory.CreateDirectory(Path.Combine(Thm, StickThemes.NewFolder, "lixo"));
        Assert.Empty(StickThemes.Read(Stick));
        Install(Folder(Pc, "thm_Azul"));
        Assert.True(NoLeftover);
        Assert.False(Directory.Exists(Path.Combine(Thm, "thm_Azul", "lixo")));
    }

    [Fact]
    public void No_room_says_how_much_to_free() =>
        Assert.Matches("sem espaço.*Libere .*MB", Text(() => Install(Folder(Pc, "thm_Azul"), free: _ => 1_000)));

    [Fact]
    public void Theme_folder_of_this_stick_is_refused()
    {
        Install(Folder(Pc, "thm_Azul"));
        Assert.Equal("Este tema já está neste pendrive.", Text(() => Install(Path.Combine(Thm, "thm_Azul"), replace: true)));
        Assert.Single(StickThemes.Read(Stick));
    }

    [Fact]
    public void List_tells_the_three_states_and_ignores_files()
    {
        Folder(Thm, "thm_A");
        Directory.CreateDirectory(Path.Combine(Thm, "thm_B"));
        Folder(Thm, "C");
        Folder(Thm, "THM_D");
        File.WriteAllText(Path.Combine(Thm, "solto.zip"), "x");
        Assert.Equal([("A", ThemeState.Ready), ("B", ThemeState.NoConfig), ("C", ThemeState.NotListed), ("D", ThemeState.NotListed)],
            StickThemes.Read(Stick).Select(t => (t.Name, t.State)));
    }

    [Fact]
    public void Remove_moves_the_whole_folder_and_only_from_THM()
    {
        Install(Folder(Pc, "thm_Azul", ("sound/a.adp", 10)));
        var theme = Assert.Single(StickThemes.Read(Stick));
        foreach (var bad in new[] { Thm, Stick, Path.Combine(Thm, ".."), Path.Combine(Thm, "thm_Azul", "sound"), Pc })
            Assert.Throws<StickEditException>(() => StickThemes.Remove(Stick, theme with { Folder = bad }, Day));
        Assert.Equal(@"TEMAS-GUARDADOS\thm_Azul 2026-12-14", StickThemes.Remove(Stick, theme, Day));
        Assert.Empty(StickThemes.Read(Stick));
        Assert.True(File.Exists(Path.Combine(Kept, "thm_Azul 2026-12-14", "sound", "a.adp")));
    }

    [Fact]
    public void Missing_stick_is_reported()
    {
        using var p = ThemePackage.Open(Folder(Pc, "thm_Azul"));
        var gone = Path.Combine(Temp, "sumiu");
        Assert.Equal(StickGameEdits.StickMissingText, Text(() => StickThemes.Install(gone, p, p.Themes[0], false, null, default)));
        Assert.False(Directory.Exists(gone));
        Assert.Throws<StickEditException>(() => StickThemes.Read(gone));
    }

    private sealed class Act(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
