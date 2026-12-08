using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>Made-up sticks for the ViewModel tests of the "Atualizar pendrive" screen. Nothing here is read from a disk.</summary>
public static class ClientSample
{
    public const long Gib = 1024L * 1024 * 1024;
    public const string Root = @"E:\";

    public static InstalledGame Iso(string code, string title, long size = Gib, string? file = null, string[]? art = null) =>
        new(new GameCode(code), title, GameStorage.IsoDvd, Path.Combine(Root, "DVD", file ?? $"{code}.{title}.iso"), size, art ?? []);

    public static InstalledGame Ul(string code, string title, long size = Gib) =>
        new(new GameCode(code), title, GameStorage.Ul, Path.Combine(Root, $"ul.{code}"), size, ["COV", "COV2", "LAB", "ICO", "LGO", "SCR", "SCR2", "BG"]);

    public static readonly string[] FullArt = ["COV", "COV2", "LAB", "ICO", "LGO", "SCR", "SCR2", "BG"];

    public static ExamResult Exam(IEnumerable<NameFix>? names = null, IEnumerable<ArtGap>? art = null,
        IEnumerable<DuplicateGroup>? duplicates = null, IEnumerable<StrayEntry>? strays = null, IEnumerable<OplFolder>? folders = null) =>
        new((names ?? []).ToList(), (art ?? []).ToList(), (duplicates ?? []).ToList(), (strays ?? []).ToList(), (folders ?? []).ToList(), []);

    public static NameFix Fix(InstalledGame game, string title) =>
        new(StickExam.KeyOf(game), game, Path.GetFileName(game.Path), title, StickExam.FinalName(game, title, IsoNaming.Old), "O nome está fora do padrão.");

    public static ArtGap Gap(InstalledGame game) =>
        new(StickExam.KeyOf(game), game, true, [Core.Art.ArtType.COV, Core.Art.ArtType.BG]);

    public static StickReading Reading(IReadOnlyList<InstalledGame> games, ExamResult? exam = null, TargetFileSystem fs = TargetFileSystem.ExFat,
        uint? serial = 7, long used = (long)(1.2 * Gib), IReadOnlyDictionary<string, int>? extents = null) =>
        new(new StickFacts(Root, "PS2", fs, 32 * Gib, 32 * Gib - used, serial), games, extents ?? new Dictionary<string, int>(), exam ?? Exam());

    public static DriveTarget Target(string root = Root, TargetFileSystem fs = TargetFileSystem.ExFat) => new(root, fs, 10 * Gib);
}
