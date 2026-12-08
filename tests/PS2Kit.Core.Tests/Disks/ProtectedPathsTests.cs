using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Tests.Disks;

public class ProtectedPathsTests
{
    private const string GuidC = @"\\?\Volume{cccccccc-0000-0000-0000-000000000000}\";
    private const string GuidG = @"\\?\Volume{99999999-0000-0000-0000-000000000000}\";

    /// <summary>C: is a local volume; X: is a SUBST letter of a folder in G:; anything else cannot be resolved.</summary>
    private static string? VolumeOf(string path) => char.ToUpperInvariant(path[0]) switch
    {
        'C' => GuidC,
        'G' or 'X' => GuidG,
        _ => null,
    };

    [Fact]
    public void Keeps_the_letter_and_the_real_volume_of_each_folder()
    {
        var p = ProtectedPaths.Build([@"C:\Windows", @"G:\PS2 Kit\"], [], VolumeOf);
        Assert.Null(p.Unresolved);
        Assert.Equal([@"C:\", GuidC, @"G:\", GuidG], p.Roots);
    }

    [Fact]
    public void User_folders_add_the_letter_and_the_real_volume_without_touching_the_rest()
    {
        var p = ProtectedPaths.Build([@"C:\Windows"], [], VolumeOf).WithUserFolders([@"G:\Jogos", @"g:\PS1", @"X:\backup"], VolumeOf);
        Assert.Null(p.Unresolved);
        Assert.Equal([@"C:\", GuidC], p.Roots);
        Assert.Equal([@"G:\", GuidG, @"X:\"], p.UserRoots);
        Assert.Equal([@"C:\", GuidC, @"G:\", GuidG, @"X:\"], p.AllRoots);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"\\servidor\jogos")] // network
    [InlineData(@"Q:\Jogos")] // drive unplugged
    [InlineData("jogos")] // not a full path
    public void User_folder_that_cannot_be_traced_is_left_out_and_refuses_nothing(string? folder)
    {
        var p = new ProtectedPaths([@"C:\"]).WithUserFolders([folder], f => char.IsAsciiLetter(f[0]) && f[1] == ':' ? VolumeOf(f) : null);
        Assert.Null(p.Unresolved);
        Assert.Empty(p.UserRoots);
        Assert.Equal([@"C:\"], p.AllRoots);
    }

    [Fact]
    public void User_folder_whose_reading_throws_is_left_out()
    {
        var p = new ProtectedPaths([@"C:\"]).WithUserFolders([@"G:\Jogos", @"C:\Jogos"], f => f[0] == 'G' ? throw new ArgumentException("x") : GuidC);
        Assert.Null(p.Unresolved);
        Assert.Equal([@"C:\", GuidC], p.UserRoots);
    }

    [Fact]
    public void Log_folder_linked_to_the_chosen_drive_protects_that_drive()
    {
        const string log = @"C:\PS2 Kit\dados\log";
        var p = ProtectedPaths.Build(ProtectedPaths.FoldersInUse(log, _ => true), [], f => f == log ? GuidG : GuidC);
        Assert.Null(p.Unresolved);
        Assert.Contains(GuidG, p.Roots);
        var stick = new DiskInfo(4, "Cruzer", "S", "U", 7, 8_000_000_000, false, false, false, 512,
            [new VolumeInfo(@"J:\", "", "FAT32", 1, 1) { AccessPaths = [@"J:\", GuidG] }]) { VolumesComplete = true };
        Assert.NotNull(DiskPolicy.WhyNot(stick, p));
        Assert.Null(DiskPolicy.WhyNot(stick, p with { Roots = [GuidC] }));
    }

    [Fact]
    public void Log_folder_not_created_yet_counts_by_its_nearest_existing_parent()
    {
        var folders = ProtectedPaths.FoldersInUse(@"C:\PS2 Kit\dados\log", f => f is @"C:\PS2 Kit" or @"C:\");
        Assert.Equal(@"C:\PS2 Kit", folders[^1]);
        Assert.Null(ProtectedPaths.FoldersInUse(@"Q:\nova\log", _ => false)[^1]); // unknown: Build refuses every disk
    }

    [Fact]
    public void Subst_letter_protects_the_volume_behind_it() =>
        Assert.Contains(GuidG, ProtectedPaths.Build([@"C:\Windows", @"X:\"], [], VolumeOf).Roots);

    [Theory]
    [InlineData(@"Z:\PS2 Kit")]
    [InlineData(@"\\servidor\pasta\PS2 Kit")]
    [InlineData("")]
    [InlineData(null)]
    public void Folder_without_a_known_volume_is_reported(string? folder)
    {
        var p = ProtectedPaths.Build([@"C:\Windows", folder], [], VolumeOf);
        Assert.NotNull(p.Unresolved);
        Assert.Contains(@"C:\", p.Roots);
    }

    [Fact]
    public void Page_files_count_even_when_the_drive_is_absent_now()
    {
        var p = ProtectedPaths.Build(
            [@"C:\Windows"], [@"?:\pagefile.sys", @"H:\pagefile.sys 1024 4096", @"\??\G:\pagefile.sys", ""], VolumeOf);
        Assert.Null(p.Unresolved);
        Assert.Equal([@"C:\", GuidC, @"H:\", @"G:\", GuidG], p.Roots);
    }

    [Fact]
    public void Unreadable_page_file_list_still_protects_the_system_drive_and_is_reported()
    {
        var p = ProtectedPaths.Build([@"C:\Windows"], null, VolumeOf);
        Assert.Contains(@"C:\", p.Roots);
        Assert.NotNull(p.Unresolved);
    }

    [Theory]
    [InlineData("pagefile.sys")]
    [InlineData(@"H:pagefile.sys")]
    [InlineData(@"\pagefile.sys")]
    [InlineData(@"\SystemRoot\pagefile.sys")]
    [InlineData(@"\Device\HarddiskVolume3\pagefile.sys")]
    [InlineData(@"\??\GLOBALROOT\Device\HarddiskVolume3\pagefile.sys")]
    [InlineData(@"\\servidor\pasta\pagefile.sys")]
    [InlineData("?pagefile.sys")]
    public void Page_file_entry_that_names_no_clear_volume_is_reported(string entry) =>
        Assert.NotNull(ProtectedPaths.Build([@"C:\Windows"], [entry], VolumeOf).Unresolved);

    [Fact]
    public void Page_file_given_by_volume_name_is_protected()
    {
        var p = ProtectedPaths.Build([@"C:\Windows"], [@"\??\Volume{99999999-0000-0000-0000-000000000000}\pagefile.sys"], _ => GuidC);
        Assert.Null(p.Unresolved);
        Assert.Contains(GuidG, p.Roots);
    }

    [Fact]
    public void Machine_without_page_file_is_read_and_empty()
    {
        Assert.Empty(ProtectedPaths.PageFilesFrom(Array.Empty<string>(), null, [])!);
        Assert.Empty(ProtectedPaths.PageFilesFrom(Array.Empty<string>(), Array.Empty<string>(), null)!);
        Assert.Null(ProtectedPaths.Build([@"C:\Windows"], ProtectedPaths.PageFilesFrom(Array.Empty<string>(), null, []), VolumeOf).Unresolved);
    }

    [Fact]
    public void Page_files_that_could_not_be_read_are_not_taken_as_none()
    {
        string[] one = [@"C:\pagefile.sys"];
        Assert.Null(ProtectedPaths.PageFilesFrom(null, one, one));
        Assert.Null(ProtectedPaths.PageFilesFrom(@"C:\pagefile.sys", one, one));
        Assert.Null(ProtectedPaths.PageFilesFrom(one, 7, one));
        Assert.Null(ProtectedPaths.PageFilesFrom(one, null, null));
        Assert.Null(ProtectedPaths.PageFilesFrom(one, one, [null]));
    }

    [Fact]
    public void Configured_existing_and_in_use_page_files_all_count() =>
        Assert.Equal(["a", "b", "c"], ProtectedPaths.PageFilesFrom(new[] { "a" }, new[] { "b" }, ["c"]));
}
