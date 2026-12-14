using PS2Kit.Core.GameConfig;

namespace PS2Kit.Core.Tests.GameConfig;

public sealed class CheatMergeTests
{
    private static Cheat C(string name, params string[] codes) => new(name, codes);

    private static readonly WideCheat Wide = new(["90100000 0C040000"],
        [C("Tela larga (16:9)", "20100010 3C013F40", "20100014 00000001")], [], null, []);

    [Fact]
    public void Empty_list_gets_mastercode_and_widescreen()
    {
        var p = CheatMerge.Plan([], Wide);
        Assert.Equal(CheatMergeKind.Adds, p.Kind);
        Assert.Equal(["Mastercode", "Tela larga (16:9)"], p.ToAdd.Select(c => c.Name));
        Assert.False(p.KeepsOwnMaster);
    }

    [Theory]
    [InlineData("Mastercode")]
    [InlineData("Ligar tudo")] // a hook inside any cheat counts
    public void Own_mastercode_is_kept_and_the_base_one_is_not_added(string name)
    {
        var p = CheatMerge.Plan([C(name, "90200000 0C050000")], Wide);
        Assert.Equal(["Tela larga (16:9)"], p.ToAdd.Select(c => c.Name));
        Assert.True(p.KeepsOwnMaster);
    }

    [Fact]
    public void A_mastercode_without_a_hook_still_gets_the_hook() =>
        Assert.Equal(["90100000 0C040000"], CheatMerge.Plan([C("Mastercode", "20000000 00000001")], Wide).ToAdd[0].Codes);

    [Fact]
    public void Same_codes_already_there()
    {
        var p = CheatMerge.Plan([C("Mastercode", "90100000 0c040000"), C("Meu 16:9", "201000103c013f40", "20100014 00000001")], Wide);
        Assert.Equal(CheatMergeKind.AlreadyThere, p.Kind);
        Assert.Empty(p.ToAdd);
    }

    [Fact]
    public void Same_codes_without_any_hook_still_get_the_hook()
    {
        var p = CheatMerge.Plan([C("Meu 16:9", "20100010 3C013F40", "20100014 00000001")], Wide);
        Assert.Equal(["Mastercode"], p.ToAdd.Select(c => c.Name));
    }

    [Fact]
    public void Same_codes_inside_the_mastercode() =>
        Assert.Equal(CheatMergeKind.AlreadyInMaster,
            CheatMerge.Plan([C("Mastercode", "90100000 0C040000", "20100010 3C013F40", "20100014 00000001")], Wide).Kind);

    [Fact]
    public void Same_name_with_other_codes_gets_a_number()
    {
        var p = CheatMerge.Plan([C("Mastercode", "90100000 0C040000"), C("Tela larga (16:9)", "20000000 00000001")], Wide);
        Assert.Equal("Tela larga (16:9) (2)", Assert.Single(p.ToAdd).Name);
    }

    [Fact]
    public void List_at_the_limit()
    {
        var full = Enumerable.Range(0, 250).Select(i => C("C" + i, "20000000 00000001")).ToList();
        var p = CheatMerge.Plan(full, Wide);
        Assert.Equal(CheatMergeKind.TooMany, p.Kind);
        Assert.Empty(p.ToAdd);
    }

    [Fact]
    public void Running_twice_adds_nothing()
    {
        var mine = new List<Cheat> { C("Vida", "20000000 00000001") };
        mine.AddRange(CheatMerge.Plan(mine, Wide).ToAdd);
        Assert.Equal(CheatMergeKind.AlreadyThere, CheatMerge.Plan(mine, Wide).Kind);
    }

    [Fact]
    public void A_broken_line_typed_by_the_user_does_not_matter() =>
        Assert.Equal(2, CheatMerge.Plan([C("", "zz", "")], Wide).ToAdd.Count);
}
