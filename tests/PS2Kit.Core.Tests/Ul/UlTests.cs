using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Tests.Ul;

public sealed class UlTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-ul-" + Guid.NewGuid().ToString("N"));

    public UlTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    private sealed class SyncProgress<T>(Action<T> a) : IProgress<T>
    {
        public void Report(T value) => a(value);
    }

    private static readonly GameCode Ffx = new("SLUS_203.12");
    private const long Mib = 1024 * 1024;

    private string MakeIso(long size, int seed = 7)
    {
        var path = Path.Combine(_dir, $"src{seed}.iso");
        var rnd = new Random(seed);
        var buf = new byte[64 * 1024];
        using var fs = File.Create(path);
        long left = size;
        while (left > 0)
        {
            rnd.NextBytes(buf);
            int n = (int)Math.Min(buf.Length, left);
            fs.Write(buf, 0, n);
            left -= n;
        }
        return path;
    }

    private static string Sha(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }

    private string NewDrive()
    {
        var drive = Path.Combine(_dir, "drive");
        Directory.CreateDirectory(drive);
        return drive;
    }

    [Fact]
    public void Crc_matches_libopl_vectors()
    {
        // Vectors from an independent port (Nold360/libopl, Python), cross-checked 01/12/2026.
        Assert.Equal(0x30C76171u, UsbaCrc32.Compute("Final Fantasy X"));
        Assert.Equal(0xC72F931Du, UsbaCrc32.Compute("Pro Evolution Soccer 6"));
        Assert.Equal(0xBA7BEEF8u, UsbaCrc32.Compute("God of War II"));
        Assert.Equal(0x935FAD90u, UsbaCrc32.Compute("A"));
        Assert.Equal(0xE221E678u, UsbaCrc32.Compute("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345"));
    }

    [Fact(Skip = "Falta fixture de ul.cfg gerada pelo USBUtil/OPL Manager")]
    public void Crc_matches_usbutil_reference() { }

    [Fact]
    public void Entry_roundtrip_is_64_bytes_with_magic_and_0x08()
    {
        var e = new UlEntry("Final Fantasy X", Ffx, 3, DiscMedia.DVD);
        var b = e.ToBytes();
        Assert.Equal(64, b.Length);
        Assert.Equal("ul.", Encoding.ASCII.GetString(b, 32, 3));
        Assert.Equal("SLUS_203.12", Encoding.ASCII.GetString(b, 35, 11));
        Assert.Equal(3, b[47]); Assert.Equal(0x14, b[48]); Assert.Equal(0x08, b[53]);
        Assert.Equal(e, UlEntry.FromBytes(b));
    }

    [Fact]
    public void Entry_layout_pads_with_zeros()
    {
        var b = new UlEntry("A", Ffx, 1, DiscMedia.CD).ToBytes();
        Assert.Equal((byte)'A', b[0]);
        Assert.All(b[1..32], x => Assert.Equal(0, x));
        Assert.Equal(0x12, b[48]);
        Assert.All(b[49..53], x => Assert.Equal(0, x));
        Assert.All(b[54..64], x => Assert.Equal(0, x));
    }

    [Fact]
    public void Entry_rejects_long_or_non_ascii_names()
    {
        Assert.Throws<ArgumentException>(() => new UlEntry(new string('A', 33), Ffx, 1, DiscMedia.DVD));
        Assert.Throws<ArgumentException>(() => new UlEntry("Pok" + (char)0xE9 + "mon", Ffx, 1, DiscMedia.DVD));
        _ = new UlEntry(new string('A', 32), Ffx, 1, DiscMedia.DVD);
    }

    [Fact]
    public void Entry_with_32_byte_name_roundtrips()
    {
        var e = new UlEntry(new string('Z', 32), Ffx, 2, DiscMedia.DVD);
        Assert.Equal(e, UlEntry.FromBytes(e.ToBytes()));
    }

    [Fact]
    public void Part_names_use_lowercase_hex_part_number()
    {
        var e = new UlEntry("Final Fantasy X", Ffx, 12, DiscMedia.DVD);
        Assert.Equal("ul.30C76171.SLUS_203.12.00", e.PartFileName(0));
        Assert.Equal("ul.30C76171.SLUS_203.12.0a", e.PartFileName(10));
        Assert.Equal("ul.30C76171.SLUS_203.12.0b", e.PartFileName(11));
    }

    [Fact]
    public void Read_missing_cfg_returns_empty_and_ignores_partial_tail()
    {
        Assert.Empty(UlCfgFile.Read(_dir));
        var e = new UlEntry("A", Ffx, 1, DiscMedia.DVD);
        File.WriteAllBytes(Path.Combine(_dir, "ul.cfg"), [.. e.ToBytes(), 1, 2, 3]);
        Assert.Equal([e], UlCfgFile.Read(_dir));
    }

    [Fact]
    public void Add_replaces_same_code_and_leaves_no_tmp()
    {
        UlCfgFile.Add(_dir, new UlEntry("Old", Ffx, 1, DiscMedia.DVD));
        UlCfgFile.Add(_dir, new UlEntry("Other", new GameCode("SLES_500.01"), 1, DiscMedia.CD));
        UlCfgFile.Add(_dir, new UlEntry("New", Ffx, 2, DiscMedia.DVD));
        var all = UlCfgFile.Read(_dir);
        Assert.Equal(2, all.Count);
        Assert.Single(all, x => x.Code == Ffx && x.Name == "New");
        Assert.False(File.Exists(Path.Combine(_dir, "ul.cfg.tmp")));
        Assert.Equal(128, new FileInfo(Path.Combine(_dir, "ul.cfg")).Length);
    }

    [Fact]
    public void Remove_keeps_other_entries_and_deletes_parts()
    {
        var a = new UlEntry("Final Fantasy X", Ffx, 2, DiscMedia.DVD);
        var b = new UlEntry("God of War II", new GameCode("SLUS_212.33"), 2, DiscMedia.DVD);
        UlCfgFile.Add(_dir, a); UlCfgFile.Add(_dir, b);
        for (int i = 0; i < 2; i++)
        {
            File.WriteAllText(Path.Combine(_dir, a.PartFileName(i)), "x");
            File.WriteAllText(Path.Combine(_dir, b.PartFileName(i)), "y");
        }
        UlCfgFile.Remove(_dir, Ffx);
        Assert.Equal([b], UlCfgFile.Read(_dir));
        Assert.False(File.Exists(Path.Combine(_dir, a.PartFileName(0))));
        Assert.False(File.Exists(Path.Combine(_dir, a.PartFileName(1))));
        Assert.True(File.Exists(Path.Combine(_dir, b.PartFileName(0))));
    }

    [Fact]
    public async Task Split_then_join_gives_identical_file()
    {
        var iso = MakeIso(3 * Mib + Mib / 2);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, new FileInfo(iso).Length, true, iso);
        var drive = NewDrive();
        var reports = new List<CopyProgress>();
        var split = new UlSplitter(Mib);

        var entry = await split.SplitAsync(disc, "Final Fantasy X", drive,
            new SyncProgress<CopyProgress>(reports.Add), CancellationToken.None);

        Assert.Equal(4, entry.Parts);
        Assert.Equal(DiscMedia.DVD, entry.Media);
        Assert.Equal([entry], UlCfgFile.Read(drive));
        Assert.Equal(Mib, new FileInfo(Path.Combine(drive, entry.PartFileName(0))).Length);
        Assert.Equal(Mib / 2, new FileInfo(Path.Combine(drive, entry.PartFileName(3))).Length);
        Assert.Empty(Directory.GetFiles(drive, "*.part"));
        Assert.NotEmpty(reports);
        Assert.Equal("Partindo o jogo", reports[0].Stage);

        var outIso = Path.Combine(_dir, "joined.iso");
        await split.JoinAsync(drive, entry, outIso, new SyncProgress<CopyProgress>(_ => { }), CancellationToken.None);
        Assert.Equal(Sha(iso), Sha(outIso));
        Assert.False(File.Exists(outIso + ".part"));
    }

    [Fact]
    public async Task Exact_multiple_of_part_size_has_no_empty_part()
    {
        var iso = MakeIso(2 * Mib, 9);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, 2 * Mib, true, iso);
        var drive = NewDrive();
        var e = await new UlSplitter(Mib).SplitAsync(disc, "X", drive,
            new SyncProgress<CopyProgress>(_ => { }), CancellationToken.None);
        Assert.Equal(2, e.Parts);
        Assert.Equal(2, Directory.GetFiles(drive).Count(f => Path.GetFileName(f) != "ul.cfg"));
    }

    [Fact]
    public async Task Cancel_midway_leaves_no_entry_and_no_named_part()
    {
        var iso = MakeIso(3 * Mib, 11);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, 3 * Mib, true, iso);
        var drive = NewDrive();
        using var cts = new CancellationTokenSource();
        long lastDone = 0;
        // Cancel after the first part has been renamed, while the second is in progress.
        var progress = new SyncProgress<CopyProgress>(p =>
        {
            lastDone = p.BytesDone;
            if (p.BytesDone > Mib + Mib / 2) cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new UlSplitter(Mib).SplitAsync(disc, "Final Fantasy X", drive, progress, cts.Token));

        Assert.True(lastDone > Mib);
        Assert.Empty(UlCfgFile.Read(drive));
        Assert.Empty(Directory.GetFiles(drive));
    }

    [Fact]
    public async Task Each_part_has_its_whole_size_reserved_before_it_is_written()
    {
        // B-12: like the ISO copy, the part's space is reserved up front so the file system can pick one contiguous run.
        const long part = 8 * Mib;
        var iso = MakeIso(part + Mib, 21);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, part + Mib, true, iso);
        var drive = NewDrive();
        var entry = new UlEntry(GameFileName.ForUl("Final Fantasy X", Ffx), Ffx, 2, DiscMedia.DVD);
        long seen = -1;
        var progress = new SyncProgress<CopyProgress>(p =>
        {
            if (seen < 0 && p.BytesDone < part)
                seen = new FileInfo(Path.Combine(drive, entry.PartFileName(0) + ".part")).Length;
        });

        await new UlSplitter(part).SplitAsync(disc, "Final Fantasy X", drive, progress, CancellationToken.None);

        Assert.Equal(part, seen);
        Assert.Equal(Mib, new FileInfo(Path.Combine(drive, entry.PartFileName(1))).Length);
    }

    [Fact]
    public async Task Parts_stay_as_part_files_until_the_last_one_is_written()
    {
        // A hard abort (process killed) must never leave a final-named part without its ul.cfg record:
        // every part keeps the .part suffix until all of them are complete.
        var iso = MakeIso(3 * Mib, 13);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, 3 * Mib, true, iso);
        var drive = NewDrive();
        var entry = new UlEntry(GameFileName.ForUl("Final Fantasy X", Ffx), Ffx, 3, DiscMedia.DVD);
        var finalSeenEarly = false;
        var partSeen = false;
        var progress = new SyncProgress<CopyProgress>(p =>
        {
            if (p.BytesDone <= Mib + Mib / 2 || p.BytesDone >= 3 * Mib) return;
            for (int i = 0; i < 3; i++)
                if (File.Exists(Path.Combine(drive, entry.PartFileName(i)))) finalSeenEarly = true;
            if (File.Exists(Path.Combine(drive, entry.PartFileName(0) + ".part"))) partSeen = true;
        });

        await new UlSplitter(Mib).SplitAsync(disc, "Final Fantasy X", drive, progress, CancellationToken.None);

        Assert.False(finalSeenEarly);
        Assert.True(partSeen);
        for (int i = 0; i < 3; i++) Assert.True(File.Exists(Path.Combine(drive, entry.PartFileName(i))));
        Assert.Empty(Directory.GetFiles(drive, "*.part"));
        Assert.Equal([entry], UlCfgFile.Read(drive));
    }

    [Fact]
    public async Task Failure_midway_removes_parts_and_keeps_existing_cfg()
    {
        var other = new UlEntry("Other", new GameCode("SLES_500.01"), 1, DiscMedia.CD);
        var drive = NewDrive();
        UlCfgFile.Add(drive, other);
        var cfgBefore = File.ReadAllBytes(Path.Combine(drive, "ul.cfg"));
        // The disc claims 3 MiB but the file has only 1.5 MiB: unexpected end of file.
        var iso = MakeIso(Mib + Mib / 2, 12);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, 3 * Mib, true, iso);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new UlSplitter(Mib).SplitAsync(disc, "X", drive, new SyncProgress<CopyProgress>(_ => { }), CancellationToken.None));

        Assert.Equal(cfgBefore, File.ReadAllBytes(Path.Combine(drive, "ul.cfg")));
        Assert.Equal(["ul.cfg"], Directory.GetFiles(drive).Select(f => Path.GetFileName(f)!).ToArray());
    }

    private static byte[] Foreign(byte[] name, string code, byte parts = 1)
    {
        var b = new byte[64];
        name.CopyTo(b, 0);
        Encoding.ASCII.GetBytes("ul.", 0, 3, b, 32);
        Encoding.ASCII.GetBytes(code, 0, code.Length, b, 35);
        b[47] = parts; b[48] = 0x14; b[53] = 0x08;
        return b;
    }

    [Fact]
    public void Foreign_records_survive_add_and_remove_byte_for_byte()
    {
        var latin = Foreign([(byte)'P', (byte)'o', (byte)'k', 0xE9, (byte)'m', (byte)'o', (byte)'n'], "SLES_111.11");
        var noCode = Foreign([(byte)'X'], "");
        File.WriteAllBytes(Path.Combine(_dir, "ul.cfg"), [.. latin, .. noCode]);

        UlCfgFile.Add(_dir, new UlEntry("Final Fantasy X", Ffx, 1, DiscMedia.DVD));
        var bytes = File.ReadAllBytes(Path.Combine(_dir, "ul.cfg"));
        Assert.Equal(192, bytes.Length);
        Assert.Equal(latin, bytes[..64]);
        Assert.Equal(noCode, bytes[64..128]);

        UlCfgFile.Remove(_dir, Ffx);
        bytes = File.ReadAllBytes(Path.Combine(_dir, "ul.cfg"));
        Assert.Equal([.. latin, .. noCode], bytes);
        Assert.Contains(UlCfgFile.Read(_dir), e => e.Code.Value == "SLES_111.11");
    }

    [Fact]
    public void Records_with_a_code_that_is_not_a_game_code_are_skipped_but_kept_in_the_file()
    {
        // The code goes into ART paths and part names: "..\x" or "abc" must never be used as one.
        var evil = Foreign([(byte)'E', (byte)'v', (byte)'i', (byte)'l'], "..\\..\\x");
        var odd = Foreign([(byte)'O'], "abc");
        var good = Foreign([(byte)'G'], "SLES_111.11");
        File.WriteAllBytes(Path.Combine(_dir, "ul.cfg"), [.. evil, .. odd, .. good]);

        var read = UlCfgFile.Read(_dir);

        Assert.Equal(["SLES_111.11"], read.Select(e => e.Code.Value));
        Assert.Throws<ArgumentException>(() => UlEntry.FromBytes(evil));
        UlCfgFile.Add(_dir, new UlEntry("Final Fantasy X", Ffx, 1, DiscMedia.DVD));
        Assert.Equal([.. evil, .. odd, .. good], File.ReadAllBytes(Path.Combine(_dir, "ul.cfg"))[..192]);
    }

    [Fact]
    public void FromBytes_cuts_name_at_first_nul()
    {
        var b = Foreign([(byte)'A', 0, (byte)'B'], "SLUS_203.12");
        Assert.Equal("A", UlEntry.FromBytes(b).Name);
    }

    [Fact]
    public void Remove_with_duplicate_codes_deletes_all_their_parts()
    {
        var a = new UlEntry("Name A", Ffx, 1, DiscMedia.DVD);
        var b = new UlEntry("Name B", Ffx, 1, DiscMedia.DVD);
        File.WriteAllBytes(Path.Combine(_dir, "ul.cfg"), [.. a.ToBytes(), .. b.ToBytes()]);
        File.WriteAllText(Path.Combine(_dir, a.PartFileName(0)), "a");
        File.WriteAllText(Path.Combine(_dir, b.PartFileName(0)), "b");
        UlCfgFile.Remove(_dir, Ffx);
        Assert.Empty(UlCfgFile.Read(_dir));
        Assert.False(File.Exists(Path.Combine(_dir, a.PartFileName(0))));
        Assert.False(File.Exists(Path.Combine(_dir, b.PartFileName(0))));
    }

    [Fact]
    public async Task Split_refuses_when_code_already_in_cfg_under_another_name()
    {
        var drive = NewDrive();
        var old = new UlEntry("Old Name", Ffx, 1, DiscMedia.DVD);
        UlCfgFile.Add(drive, old);
        var iso = MakeIso(Mib, 13);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, Mib, true, iso);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new UlSplitter(Mib).SplitAsync(disc, "New Name", drive, null!, CancellationToken.None));
        Assert.Contains("Remova", ex.Message);
        Assert.Equal([old], UlCfgFile.Read(drive));
        Assert.Single(Directory.GetFiles(drive));
    }

    [Fact]
    public async Task Split_of_empty_disc_gives_clear_error()
    {
        var iso = MakeIso(0, 14);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, 0, true, iso);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new UlSplitter(Mib).SplitAsync(disc, "X", NewDrive(), null!, CancellationToken.None));
        Assert.Contains("vazia", ex.Message);
    }

    [Fact]
    public async Task Join_refuses_existing_output_and_bad_part_size_and_accepts_null_progress()
    {
        var iso = MakeIso(2 * Mib + 10, 15);
        var disc = new DiscInfo(Ffx, DiscMedia.DVD, 2 * Mib + 10, true, iso);
        var drive = NewDrive();
        var split = new UlSplitter(Mib);
        var e = await split.SplitAsync(disc, "X", drive, null!, CancellationToken.None);

        var outIso = Path.Combine(_dir, "o.iso");
        File.WriteAllText(outIso, "keep");
        await Assert.ThrowsAsync<IOException>(() => split.JoinAsync(drive, e, outIso, null!, CancellationToken.None));
        Assert.Equal("keep", File.ReadAllText(outIso));
        File.Delete(outIso);

        var first = Path.Combine(drive, e.PartFileName(0));
        File.WriteAllBytes(first, new byte[Mib - 1]);
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => split.JoinAsync(drive, e, outIso, null!, CancellationToken.None));
        Assert.Contains("parte 1", ex.Message);
        Assert.False(File.Exists(outIso));
    }

    [Fact]
    public void Ul_rename_can_run_twice_and_finish_an_interrupted_one()
    {
        var drive = NewDrive();
        var old = new UlEntry("Nome Velho", Ffx, 2, DiscMedia.DVD);
        var fresh = new UlEntry("Nome Novo", Ffx, 2, DiscMedia.DVD);
        var other = new UlEntry("Outro", new GameCode("SLES_500.01"), 1, DiscMedia.CD);
        UlCfgFile.Add(drive, old);
        UlCfgFile.Add(drive, other);
        File.WriteAllBytes(Path.Combine(drive, old.PartFileName(0)), [1, 1]);
        // interrupted: part 1 was already moved, part 0 was not; the record still has the old name
        File.WriteAllBytes(Path.Combine(drive, fresh.PartFileName(1)), [2, 2]);

        UlCfgFile.Rename(drive, Ffx, "Nome Novo");
        UlCfgFile.Rename(drive, Ffx, "Nome Novo");   // second run: nothing left to do, must not throw

        Assert.Equal([fresh, other], UlCfgFile.Read(drive));
        Assert.Equal([1, 1], File.ReadAllBytes(Path.Combine(drive, fresh.PartFileName(0))));
        Assert.Equal([2, 2], File.ReadAllBytes(Path.Combine(drive, fresh.PartFileName(1))));
        Assert.False(File.Exists(Path.Combine(drive, old.PartFileName(0))));
    }

    [Fact]
    public void Ul_rename_of_an_unknown_game_explains_what_to_do()
    {
        var drive = NewDrive();
        var ex = Assert.Throws<InvalidOperationException>(() => UlCfgFile.Rename(drive, Ffx, "X"));
        Assert.Contains("Atualizar", ex.Message);
    }
    [Fact]
    public void ReadRecords_keeps_bytes_positions_and_counts_the_tail()
    {
        var drive = NewDrive();
        var good = new UlEntry("Final Fantasy X", Ffx, 3, DiscMedia.DVD).ToBytes();
        var accented = new UlEntry("Pokemon", new GameCode("SLES_500.01"), 1, DiscMedia.CD).ToBytes();
        accented[3] = 0xE9;            // another program wrote a Latin-1 name
        accented[60] = 0x77;           // and something in the reserved bytes
        var broken = new byte[64];
        Encoding.ASCII.GetBytes("Quebrado", 0, 8, broken, 0);
        Encoding.ASCII.GetBytes("ul.LIXO", 0, 7, broken, 32);
        File.WriteAllBytes(Path.Combine(drive, "ul.cfg"), [.. good, .. accented, .. broken, 1, 2, 3]);

        var r = UlCfgFile.ReadRecords(drive, out var tail);

        Assert.Equal(3, tail);
        Assert.Equal([0, 1, 2], r.Select(x => x.Index));
        Assert.Equal(good, r[0].Bytes);
        Assert.Equal(accented, r[1].Bytes);
        Assert.Equal("Pok" + (char)0xE9 + "mon", r[1].Name);
        Assert.Equal("SLES_500.01", r[1].Code!.Value.Value);
        Assert.Equal(1, r[1].Parts);
        Assert.Equal(0x12, r[1].Media);
        Assert.Null(r[2].Code);
        Assert.Equal("LIXO", r[2].CodeText);
        Assert.Empty(UlCfgFile.ReadRecords(Path.Combine(drive, "nada"), out var none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void RemoveRecord_takes_only_that_name_and_keeps_the_parts()
    {
        var drive = NewDrive();
        var a = new UlEntry("Alpha", Ffx, 1, DiscMedia.DVD);
        var b = new UlEntry("Beta", Ffx, 1, DiscMedia.DVD);
        var other = new UlEntry("Outro", new GameCode("SLES_500.01"), 1, DiscMedia.CD);
        File.WriteAllBytes(Path.Combine(drive, "ul.cfg"), [.. a.ToBytes(), .. other.ToBytes(), .. b.ToBytes()]);
        File.WriteAllBytes(Path.Combine(drive, a.PartFileName(0)), [1]);

        UlCfgFile.RemoveRecord(drive, a);

        Assert.Equal([.. other.ToBytes(), .. b.ToBytes()], File.ReadAllBytes(Path.Combine(drive, "ul.cfg")));
        Assert.True(File.Exists(Path.Combine(drive, a.PartFileName(0))));
        Assert.False(File.Exists(Path.Combine(drive, "ul.cfg.tmp")));
    }

    [Fact]
    public void WriteAll_replaces_the_file_and_reads_it_back()
    {
        var drive = NewDrive();
        File.WriteAllBytes(Path.Combine(drive, "ul.cfg"), [9, 9]);
        UlCfgFile.WriteAll(drive, [1, 2, 3]);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(Path.Combine(drive, "ul.cfg")));
        Assert.False(File.Exists(Path.Combine(drive, "ul.cfg.tmp")));
    }
}
