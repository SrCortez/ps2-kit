using PS2Kit.Core.Games;
using PS2Kit.Core.Library;

namespace PS2Kit.Core.Tests.Library;

public sealed class LibraryNamesTests
{
    private const string Root = @"X:\Acervo";

    private sealed class FakeTitles(string title) : ITitleLookup
    {
        public string? Find(GameCode code) => title;
    }

    private static GameCode Code(string value)
    {
        Assert.True(GameCode.TryParse(value, out var code));
        return code;
    }

    private static LibraryGame Game(string file, string? code, string sub = "", string? problem = null) =>
        new(Path.Combine(Root, sub, file), Path.GetFileNameWithoutExtension(file), 1, DateTime.UnixEpoch,
            code is null ? null : Code(code), DiscMedia.DVD, problem);

    private static LibraryNamePlan Plan(IReadOnlyList<LibraryGame> games, ITitleLookup? titles = null,
        params string[] existing)
    {
        var set = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        return LibraryNames.Plan(Root, games, titles, set.Contains);
    }

    [Theory]
    [InlineData("Formula One 05 BR", "Formula One 05 (BR)")]
    [InlineData("Kingdom Hearts PT BR", "Kingdom Hearts (BR)")]
    [InlineData("Ghost Rider - Dub PT BR", "Ghost Rider (BR) (DUB)")]
    [InlineData("Crash Twinsanity (Dublado)", "Crash Twinsanity (BR) (DUB)")]
    [InlineData("Lilo e Stitch (PT-BR)", "Lilo e Stitch (BR)")]
    [InlineData("Justice League Heroes (BR) (DUB)", "Justice League Heroes (BR) (DUB)")]
    [InlineData("Black (BR) (DUB IA)", "Black (BR) (DUB IA)")]
    [InlineData("Juiced (USA)", "Juiced (USA)")]
    [InlineData("Stitch - Experiment 626 (PT)", "Stitch - Experiment 626 (PT)")]
    [InlineData("King of Fighters XI, The (USA, Canada)", "King of Fighters XI, The (USA, Canada)")]
    [InlineData("Guitar Hero II (BR-USA)", "Guitar Hero II (BR-USA)")]
    [InlineData("Spider-Man - Friend or Foe BR", "Spider-Man - Friend or Foe (BR)")]
    [InlineData("Brasil", "Brasil")]
    [InlineData("Foo BR ", "Foo (BR)")]
    public void StandardMarks_writes_marks_one_way(string title, string expected) =>
        Assert.Equal(expected, LibraryNames.StandardMarks(title));

    [Fact]
    public void Adds_the_code_from_the_disc()
    {
        var plan = Plan([Game("Gun (BR).iso", "SLUS_212.00")]);
        var r = Assert.Single(plan.Renames);
        Assert.Equal("SLUS_212.00.Gun (BR).iso", r.ToName);
        Assert.Equal("põe o código", r.Reason);
        Assert.Equal("", r.Folder);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void Code_in_name_that_differs_from_disc_uses_disc()
    {
        var plan = Plan([Game("SLUS_200.00.Tekken 5.iso", "SCUS_974.34")]);
        var r = Assert.Single(plan.Renames);
        Assert.Equal("SCUS_974.34.Tekken 5.iso", r.ToName);
        Assert.Equal("o código do nome não é o do disco", r.Reason);
    }

    [Fact]
    public void Marks_and_code_together_list_both_reasons()
    {
        var plan = Plan([Game("Formula One 05 BR.iso", "SCES_533.98")]);
        var r = Assert.Single(plan.Renames);
        Assert.Equal("SCES_533.98.Formula One 05 (BR).iso", r.ToName);
        Assert.Equal("põe o código; escreve a marca do jeito padrão", r.Reason);
    }

    [Fact]
    public void Already_standard_name_is_left_out()
    {
        var plan = Plan([Game("SLUS_209.46.GTA San Andreas (BR).iso", "SLUS_209.46")]);
        Assert.Empty(plan.Renames);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void Other_code_forms_become_the_standard_one()
    {
        var plan = Plan([Game("SLUS-20312 Final Fantasy X.iso", "SLUS_203.12")]);
        var r = Assert.Single(plan.Renames);
        Assert.Equal("SLUS_203.12.Final Fantasy X.iso", r.ToName);
        Assert.Equal("tira espaços e símbolos", r.Reason);
    }

    [Fact]
    public void Unreadable_disc_is_skipped()
    {
        var plan = Plan([Game("Gun.iso", null, problem: "x")]);
        Assert.Empty(plan.Renames);
        Assert.Equal("Não li o código deste disco.", Assert.Single(plan.Skipped).Reason);
    }

    [Fact]
    public void Only_code_name_uses_the_database_title()
    {
        var plan = Plan([Game("SLUS_203.12.iso", "SLUS_203.12")], new FakeTitles("Final Fantasy X"));
        var rename = Assert.Single(plan.Renames);
        Assert.Equal("SLUS_203.12.Final Fantasy X.iso", rename.ToName);
        Assert.Equal("põe o nome do jogo", rename.Reason);
    }

    [Fact]
    public void Only_code_name_without_database_is_skipped()
    {
        var plan = Plan([Game("SLUS_203.12.iso", "SLUS_203.12")]);
        Assert.Empty(plan.Renames);
        Assert.Equal("Não achei um título para este jogo.", Assert.Single(plan.Skipped).Reason);
    }

    [Fact]
    public void Two_games_to_the_same_name_are_both_skipped()
    {
        var plan = Plan([Game("Gun (BR).iso", "SLUS_212.00"), Game("Gun BR.iso", "SLUS_212.00")]);
        Assert.Empty(plan.Renames);
        Assert.Equal(2, plan.Skipped.Count);
        Assert.All(plan.Skipped, s => Assert.Equal("Dois jogos desta pasta ficariam com o mesmo nome.", s.Reason));
    }

    [Fact]
    public void Same_game_in_two_folders_is_fine()
    {
        var plan = Plan([Game("Gun BR.iso", "SLUS_212.00", "A"), Game("Gun BR.iso", "SLUS_212.00", "B")]);
        Assert.Empty(plan.Skipped);
        Assert.Equal(["A", "B"], plan.Renames.Select(r => r.Folder).ToArray());
    }

    [Fact]
    public void Existing_target_is_skipped()
    {
        var plan = Plan([Game("Gun (BR).iso", "SLUS_212.00")], null, Path.Combine(Root, "SLUS_212.00.Gun (BR).iso"));
        Assert.Empty(plan.Renames);
        Assert.Equal("Já existe um arquivo com esse nome na pasta.", Assert.Single(plan.Skipped).Reason);
    }

    [Fact]
    public void Case_only_change_is_not_a_collision()
    {
        var game = Game("slus_200.01.Abc.iso", "SLUS_200.01");
        var plan = Plan([game], null, game.Path);
        var r = Assert.Single(plan.Renames);
        Assert.Equal("SLUS_200.01.Abc.iso", r.ToName);
        Assert.Equal("tira espaços e símbolos", r.Reason);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void Too_long_path_is_skipped()
    {
        var plan = Plan([Game(new string('a', 250) + ".iso", "SLUS_212.00")]);
        Assert.Empty(plan.Renames);
        Assert.Equal("O nome ficaria grande demais para o Windows.", Assert.Single(plan.Skipped).Reason);
    }

    [Fact]
    public void Uppercase_extension_becomes_lowercase()
    {
        var plan = Plan([Game("SLUS_209.46.GTA San Andreas (BR).ISO", "SLUS_209.46")]);
        var r = Assert.Single(plan.Renames);
        Assert.Equal("SLUS_209.46.GTA San Andreas (BR).iso", r.ToName);
        Assert.Equal("tira espaços e símbolos", r.Reason);
    }
}
