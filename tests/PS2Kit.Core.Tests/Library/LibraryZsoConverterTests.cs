using System.Text.Json;
using PS2Kit.Core.Library;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Tests.Library;

public sealed class LibraryZsoConverterTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-tests-" + Guid.NewGuid());
    private string Root => Path.Combine(_tmp, "acervo");
    private string RecordFile => Path.Combine(_tmp, "dados", "conversao-acervo.json");
    private readonly FakeRecycleBin _bin;
    private Func<string, long> _free = _ => long.MaxValue / 2;

    public LibraryZsoConverterTests()
    {
        Directory.CreateDirectory(Root);
        _bin = new FakeRecycleBin(Path.Combine(_tmp, "lixeira"));
    }

    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private sealed class FakeRecycleBin(string folder) : IRecycleBin
    {
        public List<string> Sent { get; } = [];
        public void Send(string path)
        {
            Directory.CreateDirectory(folder);
            File.Move(path, Path.Combine(folder, Guid.NewGuid() + "-" + Path.GetFileName(path)));
            Sent.Add(path);
        }
    }

    private sealed class SyncProgress<T>(Action<T> act) : IProgress<T>
    {
        public void Report(T value) => act(value);
    }

    private LibraryZsoConverter Converter() => new(RecordFile, p => _free(p), _bin);

    private static byte[] IsoBytes(int blocks, int seed)
    {
        var data = new byte[blocks * 2048];
        new Random(seed).NextBytes(data.AsSpan(0, data.Length / 2));   // half random, half zeros
        return data;
    }

    /// <summary>Writes <c>name.zso</c> (relative to the library) made from a fake ISO; returns the ISO bytes.</summary>
    private byte[] PutZso(string relative, int blocks = 40, int seed = 1)
    {
        var iso = IsoBytes(blocks, seed);
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var input = new MemoryStream(iso);
        using var output = File.Create(path);
        ZsoWriter.WriteAsync(input, output, 4_294_967_295L, null, CancellationToken.None).GetAwaiter().GetResult();
        return iso;
    }

    private string[] Parts() => Directory.GetFiles(Root, "*.part", SearchOption.AllDirectories);

    private async Task<ZsoConvertReport> ConvertAll(LibraryZsoConverter c, IProgress<ZsoConvertProgress>? progress = null,
        CancellationToken ct = default) =>
        await c.ConvertAsync(Root, c.Plan(Root), progress, ct);

    [Fact]
    public void Plan_lists_zso_with_iso_size_and_locks_the_ones_with_an_iso_beside()
    {
        PutZso("a.zso", 40);
        PutZso("b.zso", 10, 2);
        File.WriteAllText(Path.Combine(Root, "b.iso"), "já estava aqui");

        var plan = Converter().Plan(Root);

        Assert.Equal(2, plan.Count);
        Assert.Equal("a", plan[0].Name);
        Assert.Equal(40 * 2048, plan[0].IsoBytes);
        Assert.Equal(new FileInfo(Path.Combine(Root, "a.zso")).Length, plan[0].ZsoBytes);
        Assert.Null(plan[0].Problem);
        Assert.Equal("b", plan[1].Name);
        Assert.Equal("Já existe b.iso nesta pasta.", plan[1].Problem);
    }

    [Fact]
    public void Plan_marks_a_broken_zso()
    {
        File.WriteAllBytes(Path.Combine(Root, "lixo.zso"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18 });

        var item = Assert.Single(Converter().Plan(Root));

        Assert.NotNull(item.Problem);
    }

    [Theory]
    [InlineData(8_000_000_000_000_000_000UL)]   // absurd size
    [InlineData(0xFFFF_FFFF_FFFF_F800UL)]       // would turn negative as a long
    public void Plan_marks_a_zso_whose_header_lies_about_the_size(ulong total)
    {
        PutZso("ruim.zso");
        var path = Path.Combine(Root, "ruim.zso");
        var bytes = File.ReadAllBytes(path);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(8), total);
        File.WriteAllBytes(path, bytes);

        var item = Assert.Single(Converter().Plan(Root));

        Assert.Equal("Este .zso está danificado ou não é um ZSO; não dá para converter. Use a ISO original do jogo.", item.Problem);
        Assert.Equal(0, item.IsoBytes);
    }

    [Fact]
    public void Plan_of_a_missing_folder_says_what_to_do()
    {
        var e = Assert.Throws<DirectoryNotFoundException>(() => Converter().Plan(Path.Combine(_tmp, "nao-existe")));
        Assert.Contains("Conecte a unidade do acervo", e.Message);
    }

    [Fact]
    public void Count_counts_zso_in_subfolders()
    {
        PutZso("a.zso");
        PutZso(Path.Combine("sub", "B.ZSO"));
        File.WriteAllText(Path.Combine(Root, "c.iso"), "x");

        Assert.Equal(2, Converter().Count(Root));
    }

    [Fact]
    public async Task Convert_writes_an_identical_iso_and_keeps_the_zso()
    {
        var iso = PutZso("a.zso");
        var c = Converter();

        var report = await ConvertAll(c);

        Assert.Empty(report.Failures);
        Assert.False(report.Cancelled);
        Assert.EndsWith("a.iso", Assert.Single(report.Converted).IsoPath);
        Assert.Equal(iso, File.ReadAllBytes(Path.Combine(Root, "a.iso")));
        Assert.True(File.Exists(Path.Combine(Root, "a.zso")));
        Assert.Empty(Parts());
        Assert.Equal(1, c.UndoCount(Root));
    }

    [Fact]
    public async Task Convert_never_overwrites_an_iso_that_appeared_meanwhile()
    {
        PutZso("a.zso");
        var c = Converter();
        var plan = c.Plan(Root);
        File.WriteAllText(Path.Combine(Root, "a.iso"), "outro");

        var report = await c.ConvertAsync(Root, plan, null, CancellationToken.None);

        Assert.Contains("a.iso", Assert.Single(report.Failures));
        Assert.Empty(report.Converted);
        Assert.Equal("outro", File.ReadAllText(Path.Combine(Root, "a.iso")));
        Assert.Empty(Parts());
        Assert.Equal(0, c.UndoCount(Root));
    }

    [Fact]
    public async Task Convert_without_space_fails_that_game_and_goes_on()
    {
        PutZso("a.zso");
        PutZso(Path.Combine("sub", "b.zso"), 10, 2);
        var c = Converter();
        _free = p => string.Equals(Path.GetFullPath(p).TrimEnd('\\'), Path.GetFullPath(Root).TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase) ? 40 * 2048 : long.MaxValue / 2;

        var report = await ConvertAll(c);

        Assert.StartsWith("a: Falta espaço", Assert.Single(report.Failures));
        Assert.EndsWith("b.iso", Assert.Single(report.Converted).IsoPath);
        Assert.False(File.Exists(Path.Combine(Root, "a.iso")));
        Assert.Empty(Parts());
    }

    [Fact]
    public async Task Convert_mismatch_deletes_the_part()
    {
        PutZso("a.zso");
        var c = new LibraryZsoConverter(RecordFile, _ => long.MaxValue / 2, _bin) { AlterReadBackMd5 = _ => "diferente" };

        var report = await ConvertAll(c);

        Assert.Contains("não saiu igual ao original", Assert.Single(report.Failures));
        Assert.Empty(report.Converted);
        Assert.Empty(Parts());
        Assert.False(File.Exists(Path.Combine(Root, "a.iso")));
        Assert.True(File.Exists(Path.Combine(Root, "a.zso")));
    }

    [Fact]
    public async Task Cancel_removes_the_part_of_the_current_game_and_keeps_the_finished()
    {
        PutZso("a.zso");
        PutZso("b.zso", 10, 2);
        var c = Converter();
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress<ZsoConvertProgress>(p => { if (p.Index == 2) cts.Cancel(); });

        var report = await ConvertAll(c, progress, cts.Token);

        Assert.True(report.Cancelled);
        Assert.Single(report.Converted);
        Assert.True(File.Exists(Path.Combine(Root, "a.iso")));
        Assert.False(File.Exists(Path.Combine(Root, "b.iso")));
        Assert.Empty(Parts());
        Assert.Equal(1, c.UndoCount(Root));
        Assert.Empty(c.Leftovers(Root));
    }

    [Fact]
    public async Task An_iso_that_appears_during_the_write_is_not_overwritten()
    {
        PutZso("a.zso");
        var iso = Path.Combine(Root, "a.iso");
        var c = new LibraryZsoConverter(RecordFile, _ => long.MaxValue / 2, _bin)
        {
            BeforeRename = path => File.WriteAllText(path, "outro"),
        };

        var report = await ConvertAll(c);

        Assert.Contains("a.iso", Assert.Single(report.Failures));
        Assert.Empty(report.Converted);
        Assert.Equal("outro", File.ReadAllText(iso));
        Assert.Empty(Parts());
        Assert.Equal(0, c.UndoCount(Root));
    }

    [Fact]
    public async Task A_part_that_cannot_be_deleted_stays_recorded_as_leftover()
    {
        PutZso("a.zso");
        var part = Path.Combine(Root, "a.iso.part");
        FileStream? holder = null;
        var c = new LibraryZsoConverter(RecordFile, _ => long.MaxValue / 2, _bin)
        {
            AlterReadBackMd5 = _ =>
            {
                holder = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);   // blocks the delete
                return "diferente";
            },
        };

        try
        {
            var report = await ConvertAll(c);
            Assert.Single(report.Failures);
        }
        finally { holder?.Dispose(); }

        Assert.Equal([part], c.Leftovers(Root));
        Assert.Equal(1, c.DeleteLeftovers(Root));
        Assert.Empty(Parts());
    }

    [Fact]
    public void Plan_locks_a_zso_with_a_leftover_part_beside()
    {
        PutZso("a.zso");
        File.WriteAllText(Path.Combine(Root, "a.iso.part"), "metade");

        var item = Assert.Single(Converter().Plan(Root));

        Assert.Contains("sobra", item.Problem);
        Assert.Contains("a.iso.part", item.Problem);
    }

    [Fact]
    public async Task Record_matches_the_folder_with_or_without_the_final_backslash()
    {
        PutZso("a.zso");
        var c = Converter();
        await c.ConvertAsync(Root + Path.DirectorySeparatorChar, c.Plan(Root), null, CancellationToken.None);

        Assert.Equal(1, c.UndoCount(Root));
        Assert.Equal(1, c.UndoCount(Root.ToUpperInvariant() + Path.DirectorySeparatorChar));
    }

    [Fact]
    public async Task A_round_that_converts_nothing_keeps_the_previous_undo()
    {
        PutZso("a.zso");
        PutZso("b.zso", 10, 2);
        var c = Converter();
        var plan = c.Plan(Root);
        await c.ConvertAsync(Root, [plan[0]], null, CancellationToken.None);
        File.WriteAllText(Path.Combine(Root, "b.iso"), "outro");

        var report = await c.ConvertAsync(Root, [plan[1]], null, CancellationToken.None);

        Assert.Empty(report.Converted);
        Assert.Equal(1, c.UndoCount(Root));
    }

    [Fact]
    public async Task Undo_sends_created_isos_to_the_recycle_bin()
    {
        PutZso("a.zso");
        var c = Converter();
        await ConvertAll(c);

        var undo = c.Undo(Root);

        Assert.Equal(1, undo.Removed);
        Assert.Empty(undo.Failures);
        Assert.False(File.Exists(Path.Combine(Root, "a.iso")));
        Assert.Equal(Path.Combine(Root, "a.iso"), Assert.Single(_bin.Sent));
        Assert.True(File.Exists(Path.Combine(Root, "a.zso")));
        Assert.Equal(0, c.UndoCount(Root));
    }

    [Fact]
    public async Task Undo_keeps_an_iso_that_changed_after_conversion()
    {
        PutZso("a.zso");
        var c = Converter();
        await ConvertAll(c);
        var iso = Path.Combine(Root, "a.iso");
        File.SetLastWriteTimeUtc(iso, File.GetLastWriteTimeUtc(iso).AddMinutes(-5));

        var undo = c.Undo(Root);

        Assert.Equal(0, undo.Removed);
        Assert.StartsWith("a: a ISO ficou porque mudou depois da conversão", Assert.Single(undo.Failures));
        Assert.True(File.Exists(iso));
        Assert.Empty(_bin.Sent);
        Assert.Equal(1, c.UndoCount(Root));
    }

    [Fact]
    public async Task Undo_keeps_an_iso_whose_size_changed()
    {
        PutZso("a.zso");
        var c = Converter();
        await ConvertAll(c);
        var iso = Path.Combine(Root, "a.iso");
        var written = File.GetLastWriteTimeUtc(iso);
        using (var f = new FileStream(iso, FileMode.Open)) f.SetLength(f.Length + 2048);
        File.SetLastWriteTimeUtc(iso, written);

        var undo = c.Undo(Root);

        Assert.Equal(0, undo.Removed);
        Assert.StartsWith("a: a ISO ficou porque mudou depois da conversão", Assert.Single(undo.Failures));
        Assert.True(File.Exists(iso));
        Assert.Empty(_bin.Sent);
    }

    [Fact]
    public async Task Undo_refuses_when_the_zso_went_to_the_recycle_bin()
    {
        PutZso("a.zso");
        var c = Converter();
        var report = await ConvertAll(c);

        Assert.Empty(c.Recycle(Root, report.Converted));
        Assert.False(File.Exists(Path.Combine(Root, "a.zso")));
        using (var doc = JsonDocument.Parse(File.ReadAllText(RecordFile)))
            Assert.True(doc.RootElement.GetProperty("Items")[0].GetProperty("ZsoRecycled").GetBoolean());

        var undo = c.Undo(Root);

        Assert.Equal(0, undo.Removed);
        Assert.Contains("restaure o .zso da Lixeira antes de desfazer", Assert.Single(undo.Failures));
        Assert.True(File.Exists(Path.Combine(Root, "a.iso")));
    }

    [Fact]
    public async Task Recycle_only_sends_zso_converted_in_the_last_round()
    {
        PutZso("a.zso");
        PutZso("b.zso", 10, 2);
        var c = Converter();
        var plan = c.Plan(Root);
        await c.ConvertAsync(Root, [plan[0]], null, CancellationToken.None);

        var failures = c.Recycle(Root, [new ZsoConversion(Path.Combine(Root, "b.zso"), Path.Combine(Root, "b.iso"))]);

        Assert.Single(failures);
        Assert.True(File.Exists(Path.Combine(Root, "b.zso")));
        Assert.Empty(_bin.Sent);
    }

    [Fact]
    public void Leftovers_are_only_parts_this_program_recorded()
    {
        var part = Path.Combine(Root, "a.iso.part");
        File.WriteAllText(part, "metade");
        var alien = Path.Combine(Root, "x.iso.part");
        File.WriteAllText(alien, "de outro programa");
        Directory.CreateDirectory(Path.GetDirectoryName(RecordFile)!);
        File.WriteAllText(RecordFile, JsonSerializer.Serialize(new
        {
            Version = 1,
            LibraryFolder = Root,
            CreatedUtc = DateTime.UtcNow,
            Items = new[]
            {
                new
                {
                    ZsoPath = Path.Combine(Root, "a.zso"), IsoPath = Path.Combine(Root, "a.iso"), State = "gravando",
                    IsoBytes = 0L, IsoWrittenUtc = DateTime.MinValue, ZsoRecycled = false,
                },
            },
        }));
        var c = Converter();

        Assert.Equal([part], c.Leftovers(Root));
        Assert.Equal(1, c.DeleteLeftovers(Root));

        Assert.False(File.Exists(part));
        Assert.True(File.Exists(alien));
        Assert.Empty(c.Leftovers(Root));
    }

    [Fact]
    public async Task Record_of_another_folder_is_ignored()
    {
        PutZso("a.zso");
        var c = Converter();
        await ConvertAll(c);
        var other = Path.Combine(_tmp, "outro-acervo");
        Directory.CreateDirectory(other);

        Assert.Equal(0, c.UndoCount(other));
        Assert.Equal(0, c.Undo(other).Removed);
        Assert.Equal(1, c.UndoCount(Root));
    }

    [Fact]
    public async Task Record_of_another_folder_is_told_apart_from_no_record()
    {
        var other = Path.Combine(_tmp, "outro-acervo");
        Directory.CreateDirectory(other);
        var c = Converter();
        Assert.False(c.HasOtherRecord(other));

        PutZso("a.zso");
        await ConvertAll(c);

        Assert.False(c.HasOtherRecord(Root));
        Assert.True(c.HasOtherRecord(other));

        File.WriteAllText(RecordFile, "{\"Version\":99}");
        Assert.True(c.HasOtherRecord(Root));
    }

    // ---- Correções da revisão final ----

    private sealed class ThrowingRecycleBin(Exception e) : IRecycleBin
    {
        public void Send(string path) => throw e;
    }

    [Fact]
    public void Count_skips_zso_with_an_iso_or_a_leftover_part_beside()
    {
        PutZso("a.zso");
        PutZso("b.zso", 10, 2);
        PutZso("c.zso", 10, 3);
        File.WriteAllText(Path.Combine(Root, "b.iso"), "já convertido");
        File.WriteAllText(Path.Combine(Root, "c.iso.part"), "metade");

        Assert.Equal(1, Converter().Count(Root));
    }

    [Fact]
    public async Task Recycle_shows_the_message_of_the_recycle_bin()
    {
        PutZso("a.zso");
        var c = Converter();
        var report = await ConvertAll(c);
        var failing = new LibraryZsoConverter(RecordFile, _ => long.MaxValue / 2, new ThrowingRecycleBin(new IOException("x")));

        Assert.Equal("a: x", Assert.Single(failing.Recycle(Root, report.Converted)));
        var denied = new LibraryZsoConverter(RecordFile, _ => long.MaxValue / 2, new ThrowingRecycleBin(new UnauthorizedAccessException("y")));
        Assert.Contains("Feche os programas", Assert.Single(denied.Recycle(Root, report.Converted)));
    }

    [Fact]
    public async Task Undo_shows_the_message_of_the_recycle_bin()
    {
        PutZso("a.zso");
        await ConvertAll(Converter());
        var failing = new LibraryZsoConverter(RecordFile, _ => long.MaxValue / 2, new ThrowingRecycleBin(new IOException("x")));

        var undo = failing.Undo(Root);

        Assert.Equal(0, undo.Removed);
        Assert.Equal("a: x", Assert.Single(undo.Failures));
        Assert.Equal(1, failing.UndoCount(Root));
    }

    [Fact]
    public async Task A_new_round_keeps_the_previous_undo_until_its_first_game_is_done()
    {
        PutZso("a.zso");
        PutZso("b.zso", 10, 2);
        var c = Converter();
        var plan = c.Plan(Root);
        await c.ConvertAsync(Root, [plan[0]], null, CancellationToken.None);
        var during = new List<int>();
        var progress = new SyncProgress<ZsoConvertProgress>(_ => during.Add(Converter().UndoCount(Root)));

        var report = await c.ConvertAsync(Root, [plan[1]], progress, CancellationToken.None);

        Assert.Single(report.Converted);
        Assert.NotEmpty(during);
        Assert.All(during, n => Assert.Equal(1, n));   // "a" could still be undone if the program died meanwhile
        Assert.Equal(1, c.UndoCount(Root));
        var undo = c.Undo(Root);
        Assert.Equal(1, undo.Removed);
        Assert.True(File.Exists(Path.Combine(Root, "a.iso")));
        Assert.False(File.Exists(Path.Combine(Root, "b.iso")));
    }

    [Fact]
    public async Task A_part_that_appears_before_the_write_is_not_truncated_nor_deleted()
    {
        PutZso("a.zso");
        var part = Path.Combine(Root, "a.iso.part");
        var c = Converter();
        bool first = true;
        var progress = new SyncProgress<ZsoConvertProgress>(_ =>
        {
            if (!first) return;
            first = false;
            File.WriteAllText(part, "de outro programa");
        });

        var report = await ConvertAll(c, progress);

        Assert.Contains("a.iso.part", Assert.Single(report.Failures));
        Assert.Empty(report.Converted);
        Assert.Equal("de outro programa", File.ReadAllText(part));
        Assert.Empty(c.Leftovers(Root));
        Assert.False(File.Exists(Path.Combine(Root, "a.iso")));
    }

    [Fact]
    public async Task A_part_and_an_iso_that_appear_before_the_write_are_both_left_alone()
    {
        PutZso("a.zso");
        var part = Path.Combine(Root, "a.iso.part");
        var iso = Path.Combine(Root, "a.iso");
        var c = Converter();
        bool first = true;
        var progress = new SyncProgress<ZsoConvertProgress>(_ =>
        {
            if (!first) return;
            first = false;
            File.WriteAllText(part, "de outro programa");
            File.WriteAllText(iso, "também de outro programa");
        });

        var report = await ConvertAll(c, progress);

        Assert.Contains("a.iso.part", Assert.Single(report.Failures));
        Assert.Empty(report.Converted);
        Assert.Equal("de outro programa", File.ReadAllText(part));
        Assert.Equal("também de outro programa", File.ReadAllText(iso));
        Assert.Empty(c.Leftovers(Root));
    }

    [Fact]
    public async Task An_iso_that_vanishes_right_after_it_was_created_fails_that_game_and_the_round_goes_on()
    {
        PutZso("a.zso");
        PutZso("b.zso", 10, 2);
        var c = new LibraryZsoConverter(RecordFile, _ => long.MaxValue / 2, _bin)
        {
            // The antivirus takes the new ISO of the first game away.
            AfterRename = path => { if (Path.GetFileName(path) == "a.iso") File.Delete(path); },
        };

        var report = await ConvertAll(c);

        Assert.Equal("a: a ISO foi criada e conferida, mas sumiu da pasta logo em seguida. O .zso continua intacto. " +
                     "Confira se o antivírus não tirou o arquivo da pasta e tente de novo.", Assert.Single(report.Failures));
        Assert.Equal(Path.Combine(Root, "b.iso"), Assert.Single(report.Converted).IsoPath);
        Assert.Equal(1, c.UndoCount(Root));
        Assert.Empty(c.Leftovers(Root));
        Assert.Empty(Parts());
        Assert.DoesNotContain("gravando", File.ReadAllText(RecordFile));
    }

    [Fact]
    public async Task Undo_says_when_the_iso_is_gone()
    {
        PutZso("a.zso");
        var c = Converter();
        await ConvertAll(c);
        File.Move(Path.Combine(Root, "a.iso"), Path.Combine(Root, "Outro nome.iso"));

        Assert.Equal(0, c.UndoCount(Root));
        var undo = c.Undo(Root);

        Assert.Equal(0, undo.Removed);
        Assert.Equal("a.iso não está mais na pasta (talvez renomeada); nada a desfazer para este jogo.", Assert.Single(undo.Failures));
        Assert.Empty(_bin.Sent);
    }

    [Fact]
    public void Round_bytes_cover_writing_and_checking_of_every_game()
    {
        long[] iso = [100, 50];

        Assert.Equal((0L, 300L), LibraryZsoConverter.RoundBytes(iso, 1, checking: false, 0));
        Assert.Equal((60L, 300L), LibraryZsoConverter.RoundBytes(iso, 1, checking: false, 60));
        Assert.Equal((130L, 300L), LibraryZsoConverter.RoundBytes(iso, 1, checking: true, 30));
        Assert.Equal((200L, 300L), LibraryZsoConverter.RoundBytes(iso, 1, checking: true, 999));   // never past the game
        Assert.Equal((210L, 300L), LibraryZsoConverter.RoundBytes(iso, 2, checking: false, 10));
        Assert.Equal((300L, 300L), LibraryZsoConverter.RoundBytes(iso, 2, checking: true, 50));
    }

    [Fact]
    public async Task Round_progress_never_goes_back()
    {
        PutZso("a.zso", 40);
        PutZso("b.zso", 10, 2);
        var seen = new List<ZsoConvertProgress>();

        await ConvertAll(Converter(), new SyncProgress<ZsoConvertProgress>(seen.Add));

        Assert.All(seen, p => Assert.Equal(2L * 50 * 2048, p.RoundTotal));
        for (int i = 1; i < seen.Count; i++) Assert.True(seen[i].RoundDone >= seen[i - 1].RoundDone);
        Assert.Equal(2L * 50 * 2048, seen[^1].RoundDone);
    }
}
