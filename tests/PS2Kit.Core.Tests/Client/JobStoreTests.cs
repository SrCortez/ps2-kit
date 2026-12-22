using System.Text.Json.Nodes;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Tests.Client;

/// <summary>The job file is read with suspicion: what cannot be trusted is set aside, never used and never deleted.</summary>
public sealed class JobStoreTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-jobstore-" + Guid.NewGuid().ToString("N"));
    private string Data => Path.Combine(_tmp, "dados");
    private string JobFile => Path.Combine(Data, "trabalho-pendrive.json");
    private string RegistryFile => Path.Combine(Data, "backups.json");
    private string Aside => Path.Combine(Data, "trabalho-pendrive.ilegivel.json");

    public JobStoreTests() => Directory.CreateDirectory(Data);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private static JobState Job(ClientMode mode = ClientMode.KeepSome)
    {
        var code = new GameCode("SLUS_203.12");
        var game = new InstalledGame(code, "Final Fantasy X", GameStorage.IsoDvd, @"E:\DVD\SLUS_203.12.Final Fantasy X.iso", 123, ["COV"]);
        var stick = new StickFacts(@"E:\", "PS2", TargetFileSystem.Fat32, 32_000_000_000, 1_000_000, 0x1111_1111);
        var plan = new ClientPlan(mode, stick, ProfileId.Ps2Fat32,
            [new PlannedGame(game.Path, game, "Final Fantasy X", GameStorage.IsoDvd, "SLUS_203.12.Final Fantasy X.iso", false)],
            [], [], [new OplFolder("CFG", 100, 1)], [], [], [], new Dictionary<string, ManualArt>(),
            new SpaceSummary(1000, 200, 300, 400, 100), [], []);
        var item = new BackupItem(game.Path, BackupItemKind.Game, "Final Fantasy X", code, GameStorage.IsoDvd, DiscMedia.DVD, null,
            [new BackupFile(@"DVD\SLUS_203.12.Final Fantasy X.iso", 123, "ab")]);
        return new JobState("job1", plan, JobStage.Formatted, @"E:\", new DateTime(2026, 12, 3, 17, 0, 0, DateTimeKind.Utc))
        {
            BackupFolder = mode == ClientMode.KeepSome ? @"G:\PS2 Kit - backups\2026-12-03 PS2" : null,
            BackupId = mode == ClientMode.KeepSome ? "bk1" : null,
            BackedUp = mode == ClientMode.KeepSome ? [item] : [],
        };
    }

    /// <summary>Saves a good job and then changes its JSON by hand.</summary>
    private JobStore Tampered(Action<JsonNode> change, ClientMode mode = ClientMode.KeepSome)
    {
        var store = new JobStore(JobFile);
        store.Save(Job(mode));
        var node = JsonNode.Parse(File.ReadAllText(JobFile))!;
        change(node);
        File.WriteAllText(JobFile, node.ToJsonString());
        return store;
    }

    [Fact]
    public void A_good_job_is_loaded_and_nothing_is_reported()
    {
        var store = new JobStore(JobFile);
        store.Save(Job());

        Assert.NotNull(store.Load());
        Assert.Null(store.UnreadableFile());
        Assert.False(File.Exists(Aside));
    }

    [Fact]
    public void A_good_add_only_job_has_no_backup_folder()
    {
        var store = new JobStore(JobFile);
        store.Save(Job(ClientMode.AddOnly));

        Assert.NotNull(store.Load());
        Assert.Null(store.UnreadableFile());
    }

    [Fact]
    public void Load_tells_that_there_was_an_unreadable_job_and_keeps_telling()
    {
        // B-04: the technician must learn that a job was there; the next opening of the program still says it.
        File.WriteAllText(JobFile, "{ isto não é json");
        var store = new JobStore(JobFile);

        Assert.Null(store.Load());

        Assert.Equal(Aside, store.UnreadableFile());
        Assert.Equal(Aside, new JobStore(JobFile).UnreadableFile());
        Assert.Equal("{ isto não é json", File.ReadAllText(Aside));
    }

    [Fact]
    public void A_second_unreadable_job_does_not_replace_the_first_one_set_aside()
    {
        var store = new JobStore(JobFile);
        File.WriteAllText(JobFile, "primeiro");
        Assert.Null(store.Load());
        File.WriteAllText(JobFile, "segundo");
        Assert.Null(store.Load());

        Assert.Equal("primeiro", File.ReadAllText(Aside));
        var second = Path.Combine(Data, "trabalho-pendrive.ilegivel (2).json");
        Assert.Equal("segundo", File.ReadAllText(second));
        Assert.Equal(second, store.UnreadableFile());
    }

    [Theory]
    [InlineData(@"D:\Documentos de alguem")]                  // not a backup folder at all
    [InlineData(@"G:\PS2 Kit - backups")]                     // the parent itself
    [InlineData(@"G:\PS2 Kit - backups\a\b")]                 // deeper than a direct child
    [InlineData(@"G:\PS2 Kit - backups\a\..\..\Windows")]     // climbs out
    [InlineData(@"PS2 Kit - backups\a")]                      // not a full path
    [InlineData("")]
    public void Backup_folder_that_is_not_a_direct_child_of_the_backups_folder_is_refused(string folder)
    {
        // B-08: the folder of the job file is written to and cleaned on a resume.
        var store = Tampered(n => n["BackupFolder"] = folder);

        Assert.Null(store.Load());
        Assert.NotNull(store.UnreadableFile());
        Assert.False(File.Exists(JobFile));
    }

    [Fact]
    public void Keep_some_job_without_backup_folder_is_refused()
    {
        var store = Tampered(n => n["BackupFolder"] = null);

        Assert.Null(store.Load());
        Assert.NotNull(store.UnreadableFile());
    }

    [Theory]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData(@"\\servidor\pasta\x.iso")]
    [InlineData(@"..\fora.iso")]
    [InlineData(@"DVD\..\..\fora.iso")]
    [InlineData("DVD/../../fora.iso")]
    [InlineData(@"C:fora.iso")]
    [InlineData("")]
    public void Backed_up_file_whose_path_leaves_the_backup_folder_is_refused(string relative)
    {
        // B-08: the restore reads this path under the backup folder and copies it to the stick.
        var store = Tampered(n => n["BackedUp"]![0]!["Files"]![0]!["RelativePath"] = relative);

        Assert.Null(store.Load());
        Assert.NotNull(store.UnreadableFile());
    }

    [Theory]
    [InlineData("Staying")]
    [InlineData("Leaving")]
    [InlineData("Entering")]
    [InlineData("KeptFolders")]
    [InlineData("KeptStrays")]
    [InlineData("DeletedStrays")]
    [InlineData("ArtToFill")]
    [InlineData("ManualArt")]
    [InlineData("Problems")]
    [InlineData("Warnings")]
    [InlineData("Stick")]
    [InlineData("Space")]
    [InlineData("EnteringTitles")]
    [InlineData("EnteringNames")]
    [InlineData("EnteringPs1")]
    public void Plan_with_a_null_list_is_refused(string property)
    {
        // B-08: a null list would blow up later, in the middle of the job.
        var store = Tampered(n => n["Plan"]![property] = null);

        Assert.Null(store.Load());
        Assert.NotNull(store.UnreadableFile());
    }

    [Fact]
    public void A_job_saved_without_the_note_still_loads()
    {
        // A job saved by a version without Ps1Game.Note must still resume.
        var disc = new PS2Kit.Core.Ps1.Ps1Disc(1, PS2Kit.Core.Ps1.Ps1SourceKind.Cue, @"D:\PS1\Jogo.cue", 1000, DateTime.UtcNow);
        var ps1 = new PS2Kit.Core.Ps1.Ps1Game(disc.Path, "Jogo", "Jogo", [disc], null, null, "nota");
        var job = Job() with { Plan = Job().Plan with { EnteringPs1 = [ps1] } };
        var store = new JobStore(JobFile);
        store.Save(job);
        var node = JsonNode.Parse(File.ReadAllText(JobFile))!;
        var game = node["Plan"]!["EnteringPs1"]![0]!.AsObject();
        Assert.True(game.Remove("Note"));
        File.WriteAllText(JobFile, node.ToJsonString());

        var loaded = store.Load();

        Assert.NotNull(loaded);
        var g = Assert.Single(loaded!.Plan.EnteringPs1);
        Assert.Null(g.Note);
        Assert.Equal("Jogo", g.Name);
    }

    [Fact]
    public void Null_items_inside_the_lists_are_refused()
    {
        Assert.Null(Tampered(n => n["Plan"]!["Staying"]!.AsArray().Add(null)).Load());
        Assert.Null(Tampered(n => n["Plan"]!["Staying"]![0]!["Game"] = null).Load());
        Assert.Null(Tampered(n => n["BackedUp"]!.AsArray().Add(null)).Load());
        Assert.Null(Tampered(n => n["BackedUp"]![0]!["Files"] = null).Load());
        Assert.Null(Tampered(n => n["BackedUp"]![0]!["Key"] = null).Load());
    }

    [Fact]
    public void Runner_names_the_file_set_aside_and_the_backups_that_were_still_in_use()
    {
        // B-04: with the job unreadable, the list of backups still knows which folders a job was using.
        var registry = new BackupRegistry(RegistryFile);
        registry.Add(new BackupEntry("bk1", @"G:\PS2 Kit - backups\a", DateTime.UtcNow, "PS2", 2, 10) { JobId = "job1" });
        registry.Add(new BackupEntry("bk0", @"G:\PS2 Kit - backups\velho", DateTime.UtcNow, "OUTRO", 1, 10));
        File.WriteAllText(JobFile, "{ isto não é json");
        var runner = new ClientJobRunner(new JobStore(JobFile), registry,
            new ClientPorts(new FakeVolumeReader(), new FakeDiskOfPath(), _ => 1, new FakeGameAdder(), new FakeArtFiller(), () => DateTime.UtcNow));

        Assert.Null(runner.Pending);
        var unreadable = runner.Unreadable();

        Assert.NotNull(unreadable);
        Assert.Equal(Aside, unreadable.File);
        Assert.Equal([@"G:\PS2 Kit - backups\a"], unreadable.BackupFolders);
        Assert.True(File.Exists(Aside));
        Assert.Equal(2, registry.Entries().Count);   // nothing was deleted or freed
        Assert.Equal("job1", registry.Entries().Single(e => e.Id == "bk1").JobId);
    }

    [Fact]
    public void Runner_reports_nothing_without_a_file_set_aside()
    {
        var runner = new ClientJobRunner(new JobStore(JobFile), new BackupRegistry(RegistryFile),
            new ClientPorts(new FakeVolumeReader(), new FakeDiskOfPath(), _ => 1, new FakeGameAdder(), new FakeArtFiller(), () => DateTime.UtcNow));

        Assert.Null(runner.Unreadable());
    }
}
