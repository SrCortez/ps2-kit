using System.Text.Json;
using PS2Kit.Core.Library;

namespace PS2Kit.Core.Tests.Library;

/// <summary>Only text is compared here: <c>X:\</c> does not have to exist and the disk is never touched.</summary>
public sealed class LibraryPathsTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid());
    private string RecordFile => Path.Combine(_tmp, "organizacao-acervo.json");

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    [Theory]
    [InlineData(@"X:\", @"X:\")]
    [InlineData(@"X:\Jogos", @"X:\Jogos\")]
    [InlineData(@"X:\Jogos\", @"X:\Jogos\")]
    public void Root_ends_with_exactly_one_separator(string folder, string expected) =>
        Assert.Equal(expected, LibraryPaths.Root(folder));

    [Theory]
    [InlineData(@"X:\", @"X:\a.zso", true)]
    [InlineData(@"X:\", @"X:\PS2\a.zso", true)]
    [InlineData(@"X:\", @"Y:\PS2\a.zso", false)]
    [InlineData(@"X:\Jogos", @"X:\Jogos\PS2\a.zso", true)]
    [InlineData(@"X:\Jogos\", @"X:\Jogos\a.zso", true)]
    [InlineData(@"X:\Jogos", @"X:\Jogos2\a.zso", false)]
    [InlineData(@"X:\Jogos", @"X:\Jogos\..\a.zso", false)]
    [InlineData(@"X:\Jogos", @"X:\a.zso", false)]
    public void IsInside_works_for_a_drive_root_and_for_a_folder(string library, string path, bool expected) =>
        Assert.Equal(expected, LibraryPaths.IsInside(library, path));

    [Fact]
    public void SameFolder_ignores_the_final_separator_and_the_case()
    {
        Assert.True(LibraryPaths.SameFolder(@"X:\Jogos", @"x:\jogos\"));
        Assert.True(LibraryPaths.SameFolder(@"X:\", @"x:\"));
        Assert.False(LibraryPaths.SameFolder(@"X:\Jogos", @"X:\Jogos2"));
    }

    private LibraryRenamer RenamerWithRecord(string libraryFolder, params (string From, string To)[] moves)
    {
        Directory.CreateDirectory(_tmp);
        File.WriteAllText(RecordFile, JsonSerializer.Serialize(new
        {
            Version = 1,
            LibraryFolder = libraryFolder,
            CreatedUtc = DateTime.UtcNow,
            Moves = moves.Select(m => new { m.From, m.To }).ToArray(),
        }));
        return new LibraryRenamer(RecordFile);
    }

    [Fact]
    public void Rename_record_of_a_library_at_a_drive_root_can_be_undone()
    {
        var renamer = RenamerWithRecord(@"X:\",
            (@"X:\PS2\a.iso", @"X:\PS2\SLUS_200.01.A.iso"), (@"X:\b.iso", @"X:\SLUS_200.02.B.iso"));

        Assert.Equal(2, renamer.UndoCount(@"X:\"));
    }

    [Fact]
    public void Rename_record_matches_the_folder_with_or_without_the_final_backslash()
    {
        var renamer = RenamerWithRecord(@"X:\Jogos", (@"X:\Jogos\a.iso", @"X:\Jogos\SLUS_200.01.A.iso"));

        Assert.Equal(1, renamer.UndoCount(@"X:\Jogos\"));
        Assert.Equal(1, renamer.UndoCount(@"x:\jogos"));
        Assert.Equal(0, renamer.UndoCount(@"X:\Jogos2"));
    }
}
