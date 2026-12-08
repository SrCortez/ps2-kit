using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Games;

public sealed class GameTitleTests
{
    [Theory]
    [InlineData("SLUS_203.12.God of War II (BR).iso", "God of War II (BR)")]
    [InlineData("SLUS_203.12 God of War II (BR).iso", "God of War II (BR)")]
    [InlineData("SLUS-20312 Tekken 5.iso", "Tekken 5")]
    [InlineData("SLUS20312 - Tekken 5.iso", "Tekken 5")]
    [InlineData("[SLUS-20312] Tekken 5.iso", "Tekken 5")]
    [InlineData("(SLUS-20312) Tekken 5.zso", "Tekken 5")]
    [InlineData("Final Fantasy X [Tradução] Disc 1.iso", "Final Fantasy X [Tradução] Disc 1")]
    [InlineData("Tekken 5 SLUS_209.99.iso", "Tekken 5 SLUS_209.99")]
    [InlineData("God of War (SLUS-20778).iso", "God of War (SLUS-20778)")]
    [InlineData("SLUS_203.12.iso", null)]
    [InlineData("SLUS-20312.iso", null)]
    public void FromFileName_strips_leading_code_only(string file, string? expected) =>
        Assert.Equal(expected, GameTitle.FromFileName(file));

    private sealed class Db(Dictionary<string, string> map) : ITitleLookup
    {
        public string? Find(GameCode code) => map.GetValueOrDefault(code.Value);
    }

    private static readonly GameCode Ffx = new("SLUS_203.12");

    [Fact]
    public void For_falls_back_to_database_when_file_name_is_only_a_code() =>
        Assert.Equal("Final Fantasy X",
            GameTitle.For("SLUS_203.12.iso", Ffx, new Db(new() { ["SLUS_203.12"] = "Final Fantasy X" })));

    [Fact]
    public void For_falls_back_to_code_without_database() =>
        Assert.Equal("SLUS_203.12", GameTitle.For("SLUS_203.12.iso", Ffx, null));

    [Fact]
    public void For_prefers_file_name_over_database() =>
        Assert.Equal("God of War II (BR)",
            GameTitle.For("SLUS_203.12.God of War II (BR).iso", Ffx, new Db(new() { ["SLUS_203.12"] = "Outra coisa" })));

    [Theory]
    [InlineData(TargetFileSystem.ExFat, IsoNaming.New)]
    [InlineData(TargetFileSystem.Fat32, IsoNaming.Old)]
    [InlineData(TargetFileSystem.Ntfs, IsoNaming.Old)]
    [InlineData(TargetFileSystem.Other, IsoNaming.Old)]
    public void GameNaming_follows_file_system(TargetFileSystem fs, IsoNaming expected) =>
        Assert.Equal(expected, GameNaming.For(fs));
}
