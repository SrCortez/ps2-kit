using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Client;

public sealed class BackupRegistryTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-bkreg-" + Guid.NewGuid().ToString("N"));
    private string Drive => Path.Combine(_tmp, "unidade");
    private string RegFile => Path.Combine(_tmp, "dados", "backups.json");
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Old = Now.AddDays(-5);

    public BackupRegistryTests() => Directory.CreateDirectory(Drive);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private BackupRegistry Reg() => new(RegFile);

    /// <summary>A backup folder with a manifest (2 games, 30 bytes) and a registry entry.</summary>
    private BackupEntry Make(string id, string name = "b1", DateTime? created = null, string? jobId = null,
        bool unrestored = false, bool manifest = true, string? manifestId = null)
    {
        var folder = Path.Combine(Drive, BackupRegistry.ParentFolder, name);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "dado.bin"), new byte[30]);
        if (manifest)
        {
            var stick = new StickFacts(@"E:\", "PS2", TargetFileSystem.Fat32, 1000, 500, 1u);
            BackupItem G(string k, long size) => new(k, BackupItemKind.Game, k, new GameCode("SLUS_203.12"), GameStorage.IsoDvd, DiscMedia.DVD, null,
                [new BackupFile(k + ".iso", size, "ab")]);
            BackupWriter.WriteManifest(folder, new BackupManifest(BackupManifest.ProgramMark, 1, manifestId ?? id,
                created ?? Old, stick, ProfileId.Ps2Fat32, [G("a", 10), G("b", 20)]));
        }
        var e = new BackupEntry(id, folder, created ?? Old, "PS2", 99, 12345) { JobId = jobId, HasUnrestored = unrestored };
        Reg().Add(e);
        return e;
    }

    [Fact]
    public void Folders_still_needed_are_those_of_a_job_or_with_something_that_did_not_come_back()
    {
        Make("livre", "a");
        var job = Make("job", "b", jobId: "t1");
        var kept = Make("ficou", "c", unrestored: true);
        Assert.Equal([job.Folder, kept.Folder], Reg().FoldersStillNeeded());
        Reg().ClearJob("job");
        Assert.Equal([kept.Folder], Reg().FoldersStillNeeded());
    }

    [Fact]
    public void No_list_or_an_unreadable_one_needs_no_folder()
    {
        Assert.Empty(Reg().FoldersStillNeeded());
        Directory.CreateDirectory(Path.GetDirectoryName(RegFile)!);
        File.WriteAllText(RegFile, "{ isto não é a lista");
        Assert.Empty(Reg().FoldersStillNeeded());
    }

    [Fact]
    public void User_data_folders_are_the_two_games_folders_and_the_backups_still_needed()
    {
        Make("livre", "a");
        var job = Make("job", "b", jobId: "t1");
        var paths = new ClientDataPaths(Path.Combine(_tmp, "dados"));
        Assert.Equal([job.Folder], UserDataFolders.Read(paths));
        new PS2Kit.Core.Settings.SettingsStore(paths.Settings).Save(new(@"D:\Jogos", @"E:\PS1"));
        Assert.Equal([@"D:\Jogos", @"E:\PS1", job.Folder], UserDataFolders.Read(paths));
        new PS2Kit.Core.Settings.SettingsStore(paths.Settings).Save(new(" ", null));
        Assert.Equal([job.Folder], UserDataFolders.Read(paths));
    }

    [Fact]
    public void Network_library_folder_is_protected_too_even_with_the_function_hidden()
    {
        var paths = new ClientDataPaths(Path.Combine(_tmp, "dados"));
        new PS2Kit.Core.Settings.SettingsStore(paths.Settings).Save(
            new(@"D:\Jogos") { NetworkFolder = new PS2Kit.Core.Sharing.NetworkFolder(@"D:\PS2Rede", @"\\?\Volume{1}\") });
        Assert.Equal([@"D:\Jogos", @"D:\PS2Rede"], UserDataFolders.Read(paths));
    }

    [Fact]
    public void Folders_of_super_nintendo_roms_and_of_ps1_fixes_are_protected_too()
    {
        var paths = new ClientDataPaths(Path.Combine(_tmp, "dados"));
        new PS2Kit.Core.Settings.SettingsStore(paths.Settings).Save(
            new(@"D:\Jogos") { SnesFolder = @"F:\SNES", Ps1FixesFolder = @"G:\Correcoes" });
        Assert.Equal([@"D:\Jogos", @"F:\SNES", @"G:\Correcoes"], UserDataFolders.Read(paths));
        // The rule of the network library keeps looking only at the games folders.
        Assert.Equal([@"D:\Jogos"], UserDataFolders.Games(paths));
    }

    [Fact]
    public void Unreadable_list_is_set_aside_and_never_written_over()
    {
        // B-11: the old records stay on disk for inspection; the next save starts a new list beside them.
        Directory.CreateDirectory(Path.GetDirectoryName(RegFile)!);
        File.WriteAllText(RegFile, "{ isto não é a lista");

        Assert.Empty(Reg().Entries());
        Make("novo");

        var aside = Path.Combine(Path.GetDirectoryName(RegFile)!, "backups.ilegivel.json");
        Assert.Equal("{ isto não é a lista", File.ReadAllText(aside));
        Assert.Equal("novo", Assert.Single(Reg().Entries()).Id);
    }

    [Fact]
    public void A_second_unreadable_list_does_not_replace_the_first_one_set_aside()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RegFile)!);
        File.WriteAllText(RegFile, "primeira");
        Assert.Empty(Reg().Entries());
        File.WriteAllText(RegFile, "segunda");
        Assert.Empty(Reg().Entries());

        var dir = Path.GetDirectoryName(RegFile)!;
        Assert.Equal("primeira", File.ReadAllText(Path.Combine(dir, "backups.ilegivel.json")));
        Assert.Equal("segunda", File.ReadAllText(Path.Combine(dir, "backups.ilegivel (2).json")));
    }

    [Fact]
    public void List_in_use_offers_nothing_and_is_never_written_over()
    {
        // B-11: a list that cannot be opened right now is not an empty list: nothing is offered and nothing is saved.
        Make("a");
        var before = File.ReadAllText(RegFile);
        using (new FileStream(RegFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Empty(Reg().ReadyForCleanup(Now, null));
            Assert.ThrowsAny<IOException>(() => Reg().MarkUnrestored("a"));
            Assert.ThrowsAny<IOException>(() => Reg().Add(new BackupEntry("b", "x", Old, "PS2", 1, 1)));
        }
        Assert.Equal(before, File.ReadAllText(RegFile));
        Assert.Equal("a", Assert.Single(Reg().ReadyForCleanup(Now, null)).Id);
    }

    [Fact]
    public void Only_folders_with_our_manifest_are_offered()
    {
        Make("ok", "a");
        Make("nomanifest", "b", manifest: false);
        Make("otherid", "c", manifestId: "outro");
        var list = Reg().ReadyForCleanup(Now, null);
        Assert.Equal("ok", Assert.Single(list).Id);
    }

    [Theory]
    [InlineData(23.99, false)]
    [InlineData(24.0, true)]
    public void Only_older_than_one_day(double hours, bool offered)
    {
        Make("x", created: Now.AddHours(-hours));
        Assert.Equal(offered, Reg().ReadyForCleanup(Now, null).Count == 1);
    }

    [Fact]
    public void Half_done_job_is_never_offered()
    {
        Make("a", "a", jobId: "job-1");
        Make("b", "b");
        Assert.Equal("b", Assert.Single(Reg().ReadyForCleanup(Now, null)).Id);
    }

    [Fact]
    public void Active_job_backup_is_not_offered()
    {
        Make("a", "a", jobId: "job-1");
        Make("b", "b");
        Assert.Equal("b", Assert.Single(Reg().ReadyForCleanup(Now, "job-1")).Id);
        // a backup id is not a job id
        Assert.Equal("b", Assert.Single(Reg().ReadyForCleanup(Now, "b")).Id);
    }

    [Fact]
    public void Unrestored_backup_is_never_offered_nor_deleted()
    {
        var e = Make("u", unrestored: true);
        Assert.Empty(Reg().ReadyForCleanup(Now, null));
        var r = Reg().Delete([e], Now);
        Assert.Equal(0, r.Deleted);
        Assert.Single(r.NotDeleted);
        Assert.True(Directory.Exists(e.Folder));
    }

    [Fact]
    public void Disconnected_drive_is_not_listed_but_kept()
    {
        var e = Make("a");
        var away = Path.Combine(_tmp, "unidade-fora");
        Directory.Move(Drive, away);
        Assert.Empty(Reg().ReadyForCleanup(Now, null));
        Assert.Single(Reg().Entries());
        Directory.Move(away, Drive);
        Assert.Equal("a", Assert.Single(Reg().ReadyForCleanup(Now, null)).Id);
        Assert.True(Directory.Exists(e.Folder));
    }

    [Fact]
    public void Games_and_size_come_from_the_manifest()
    {
        Make("a");
        var e = Assert.Single(Reg().ReadyForCleanup(Now, null));
        Assert.Equal(2, e.Games);
        Assert.Equal(30, e.SizeBytes);
    }

    [Fact]
    public void Delete_removes_folder_and_entry_and_reports_freed_bytes()
    {
        var e = Make("a");
        var chosen = Reg().ReadyForCleanup(Now, null);
        var r = Reg().Delete(chosen, Now);
        Assert.Equal(1, r.Deleted);
        Assert.Equal(30, r.FreedBytes);
        Assert.Empty(r.NotDeleted);
        Assert.False(Directory.Exists(e.Folder));
        Assert.Empty(Reg().Entries());
    }

    [Fact]
    public void Delete_checks_again_and_never_touches_other_folders()
    {
        var a = Make("a", "a");
        var b = Make("b", "b");
        var keep = Make("k", "k");
        var offered = Reg().ReadyForCleanup(Now, null);
        Assert.Contains(offered, x => x.Id == "k"); // the unchosen one is offered but not chosen
        var chosen = offered.Where(x => x.Id != "k").ToList();
        // the manifest of "a" disappears after listing
        File.Delete(Path.Combine(a.Folder, BackupManifest.FileName));
        var r = Reg().Delete(chosen, Now);
        Assert.Equal(1, r.Deleted);
        var fail = Assert.Single(r.NotDeleted);
        Assert.False(string.IsNullOrWhiteSpace(fail.Message));
        Assert.True(Directory.Exists(a.Folder));
        Assert.False(Directory.Exists(b.Folder));
        Assert.True(Directory.Exists(keep.Folder));
        Assert.True(File.Exists(Path.Combine(keep.Folder, "dado.bin")));
        Assert.Equal(["a", "k"], Reg().Entries().Select(x => x.Id).Order().ToArray());
    }

    [Fact]
    public void Delete_refuses_folder_outside_our_parent_folder()
    {
        var outside = Path.Combine(Drive, "Outros", "b1");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "x.bin"), [1]);
        // a valid manifest with the matching id: only the parent-folder guard can refuse it
        var stick = new StickFacts(@"E:\", "PS2", TargetFileSystem.Fat32, 1000, 500, 1u);
        BackupWriter.WriteManifest(outside, new BackupManifest(BackupManifest.ProgramMark, 1, "o", Old, stick, ProfileId.Ps2Fat32, []));
        var e = new BackupEntry("o", outside, Old, "PS2", 0, 0);
        Reg().Add(e);
        var r = Reg().Delete([e], Now);
        Assert.Equal(0, r.Deleted);
        Assert.Contains("PS2 Kit - backups", Assert.Single(r.NotDeleted).Message);
        Assert.True(File.Exists(Path.Combine(outside, "x.bin")));
    }

    [Fact]
    public void Unreachable_folder_is_reported_without_throwing_and_does_not_stop_the_batch()
    {
        var good = Make("g", "g");
        var gone = new BackupEntry("z", Path.Combine(_tmp, "unidade-removida", BackupRegistry.ParentFolder, "z"), Old, "PS2", 0, 0);
        Reg().Add(gone);
        var r = Reg().Delete([gone, good], Now);
        Assert.Equal(1, r.Deleted);
        Assert.Equal("PS2 (" + Old.ToLocalTime().ToString("dd/MM/yyyy HH:mm") + ")", Assert.Single(r.NotDeleted).Name);
        Assert.False(Directory.Exists(good.Folder));
    }

    [Fact]
    public void Delete_refuses_when_job_was_attached_after_listing_and_when_not_in_registry()
    {
        var e = Make("a");
        var chosen = Reg().ReadyForCleanup(Now, null);
        Reg().Add(e with { JobId = "novo" });
        var r = Reg().Delete(chosen, Now);
        Assert.Equal(0, r.Deleted);
        Assert.True(Directory.Exists(e.Folder));

        var ghost = new BackupEntry("fantasma", e.Folder, Old, "PS2", 0, 0);
        Assert.Single(Reg().Delete([ghost], Now).NotDeleted);
        Assert.True(Directory.Exists(e.Folder));
    }
}
