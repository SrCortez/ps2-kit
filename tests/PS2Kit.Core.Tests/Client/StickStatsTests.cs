using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Client;

public sealed class StickStatsTests
{
    private const long Gib = 1073741824;
    private static InstalledGame G(GameStorage s, long bytes) => new(new GameCode("SLUS_200.00"), "t", s, "x", bytes, []);

    [Fact] public void No_games_gives_null() => Assert.Null(StickStats.Line([]));

    [Fact]
    public void Mixed_stick_line()
    {
        var games = new[] { G(GameStorage.IsoDvd, Gib), G(GameStorage.IsoDvd, Gib), G(GameStorage.Ul, Gib / 2), G(GameStorage.Ps1, Gib / 4) };
        Assert.Equal("PS2: 3 jogos (2,5 GB) · DVD 2 · ul 1 · PS1: 1 jogo (0,3 GB) · Total: 2,8 GB", StickStats.Line(games));
    }

    [Fact]
    public void Only_ps1_line() =>
        Assert.Equal("PS1: 1 jogo (0,3 GB) · Total: 0,3 GB", StickStats.Line([G(GameStorage.Ps1, Gib / 4)]));

    [Fact]
    public void Single_cd_game_uses_singular() =>
        Assert.Equal("PS2: 1 jogo (1,0 GB) · CD 1 · Total: 1,0 GB", StickStats.Line([G(GameStorage.IsoCd, Gib)]));
}
