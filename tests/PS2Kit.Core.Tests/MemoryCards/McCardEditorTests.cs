using System.Security.Cryptography;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>
/// Putting a save on a card, in memory. What is checked here is read back with the test's own reader (CardBuilder), not only
/// with McCard: a mistake in the program's reading must not hide a mistake in its writing.
/// </summary>
public sealed class McCardEditorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.FromHours(-3));

    private static McSaveData Save(string folder, params (string Name, byte[] Data)[] files) =>
        new(folder, 0x8427, CardBuilder.Date(Now.AddDays(-1)), CardBuilder.Date(Now.AddDays(-1)), 0,
            files.Select(f => new McFile(f.Name, 0x8497, CardBuilder.Date(Now.AddDays(-2)), CardBuilder.Date(Now.AddDays(-2)), 0, f.Data)).ToList());

    private static async Task<CardBuilder> Card(int saves = 0)
    {
        var b = await CardBuilder.NewAsync(8);
        for (int i = 0; i < saves; i++)
            b.AddSave($"BASLUS-2000{i}S{i}", [("icon.sys", CardBuilder.Icon($"Jogo {i}", "")), ($"d{i}", CardBuilder.Data(1000 + i * 1500, 100 + i))], CardBuilder.Made.AddDays(i));
        return b;
    }

    private static void AssertSaveIs(CardBuilder after, McSaveData save)
    {
        Assert.Contains(save.Folder, after.SaveNames());
        foreach (var f in save.Files)
        {
            Assert.Equal(f.Data, after.ReadFile(save.Folder, f.Name));
            var at = after.FileEntry(save.Folder, f.Name);
            Assert.Equal(f.Mode, after.U16(at));
            Assert.Equal(f.Created, BitConverter.ToUInt64(after.Bytes, at + 8));
            Assert.Equal(f.Modified, BitConverter.ToUInt64(after.Bytes, at + 24));
        }
    }

    [Fact]
    public async Task Imported_save_reads_back_equal()
    {
        var card = McCard.Open((await Card(1)).Bytes);
        var save = Save("BESLES-55555NOVO", ("icon.sys", CardBuilder.Icon("Novo", "Save")), ("dados", CardBuilder.Data(7000, 1)), ("vazio", []));

        var image = McCardEditor.Import(card, save, replace: false, Now);

        AssertSaveIs(CardBuilder.From(image), save);
        Assert.True(McCard.Open(image).ReadSave(save.Folder).SameAs(save));
    }

    [Fact]
    public async Task Export_and_import_into_another_card_is_byte_identical()
    {
        var source = await Card(3);
        var from = McCard.Open(source.Bytes).ReadSave("BASLUS-20001S1");
        var psu = PsuFile.Write(from);

        var image = McCardEditor.Import(McCard.Open((await Card()).Bytes), PsuFile.Read(psu), replace: false, Now);

        var target = CardBuilder.From(image);
        foreach (var f in from.Files) Assert.Equal(source.ReadFile("BASLUS-20001S1", f.Name), target.ReadFile("BASLUS-20001S1", f.Name));
        Assert.Equal(psu, PsuFile.Write(McCard.Open(image).ReadSave("BASLUS-20001S1")));
    }

    [Fact]
    public async Task Other_saves_stay_identical()
    {
        var before = await Card(5);
        var card = McCard.Open(before.Bytes);

        var after = CardBuilder.From(McCardEditor.Import(card, Save("NOVO", ("x", CardBuilder.Data(20000, 3))), false, Now));

        foreach (var folder in before.SaveNames())
        {
            Assert.Equal(before.Bytes.AsSpan(before.RootEntry(folder), 512).ToArray(), after.Bytes.AsSpan(after.RootEntry(folder), 512).ToArray());
            var i = int.Parse(folder[^1..]);
            foreach (var name in new[] { "icon.sys", $"d{i}" })
            {
                Assert.Equal(before.ReadFile(folder, name), after.ReadFile(folder, name));
                Assert.Equal(before.Bytes.AsSpan(before.FileEntry(folder, name), 512).ToArray(), after.Bytes.AsSpan(after.FileEntry(folder, name), 512).ToArray());
            }
        }
    }

    [Fact]
    public async Task The_open_card_is_never_changed()
    {
        var card = McCard.Open((await Card(2)).Bytes);
        var hash = SHA256.HashData(card.Image);

        McCardEditor.Import(card, Save("NOVO", ("x", [1, 2, 3])), false, Now);
        Assert.Throws<MemoryCardException>(() => McCardEditor.Import(card, Save("BASLUS-20000S0", ("x", [1])), false, Now));

        Assert.Equal(hash, SHA256.HashData(card.Image));
    }

    [Fact]
    public async Task Root_grows_to_a_new_cluster_when_full()
    {
        var b = await Card(2);   // ".", "..", 2 saves: two root clusters, both full
        var card = McCard.Open(b.Bytes);
        Assert.Equal(2, card.RootClusters.Count);

        var after = CardBuilder.From(McCardEditor.Import(card, Save("NOVO", ("x", [9])), false, Now));

        Assert.Equal(5, after.RootLength);
        var chain = after.Chain(0);
        Assert.Equal(3, chain.Count);
        Assert.Equal("NOVO", after.NameAt(after.Abs(chain[2])));
        Assert.All(after.Bytes.AsSpan(after.Abs(chain[2]) + 512, 512).ToArray(), x => Assert.Equal(0, x));
        Assert.Equal(CardBuilder.Date(Now), BitConverter.ToUInt64(after.Bytes, after.Abs(0) + 24));   // "." of the root: modified now
    }

    [Fact]
    public async Task Deleted_root_entry_is_reused_and_the_count_stays()
    {
        var b = await Card(3);
        const int index = 3;   // ".", "..", S0, S1, S2
        Assert.Equal(b.EntryOffset(0, index), b.RootEntry("BASLUS-20001S1"));
        b.DeleteSave("BASLUS-20001S1");
        var length = b.RootLength;

        var after = CardBuilder.From(McCardEditor.Import(McCard.Open(b.Bytes), Save("NOVO", ("x", [9])), false, Now));

        Assert.Equal(length, after.RootLength);
        Assert.Equal(after.EntryOffset(0, index), after.RootEntry("NOVO"));
    }

    [Fact]
    public async Task Dot_and_dot_dot_of_the_folder_match_the_design()
    {
        var b = await Card(1);
        var save = Save("NOVO", ("x", [9]));

        var after = CardBuilder.From(McCardEditor.Import(McCard.Open(b.Bytes), save, false, Now));

        var root = after.RootEntry("NOVO");
        var rootIndex = after.RootLength - 1;
        Assert.Equal(3u, after.U32(root + 4));
        var dot = after.EntryOffset((int)after.U32(root + 16), 0);
        var dotDot = after.EntryOffset((int)after.U32(root + 16), 1);
        Assert.Equal(".", after.NameAt(dot));
        Assert.Equal("..", after.NameAt(dotDot));
        foreach (var e in new[] { dot, dotDot })
        {
            Assert.Equal(0x8427, after.U16(e));
            Assert.Equal(0u, after.U32(e + 4));
            Assert.Equal(0u, after.U32(e + 16));
        }
        Assert.Equal((uint)rootIndex, after.U32(dot + 20));
        Assert.Equal(save.Created, BitConverter.ToUInt64(after.Bytes, root + 8));
        Assert.Equal(save.Modified, BitConverter.ToUInt64(after.Bytes, root + 24));
    }

    [Fact]
    public async Task Empty_file_gets_cluster_ffffffff()
    {
        var after = CardBuilder.From(McCardEditor.Import(McCard.Open((await Card()).Bytes), Save("NOVO", ("vazio", [])), false, Now));
        Assert.Equal(0xFFFFFFFFu, after.U32(after.FileEntry("NOVO", "vazio") + 16));
        Assert.Equal(0u, after.U32(after.FileEntry("NOVO", "vazio") + 4));
    }

    [Fact]
    public async Task Last_cluster_is_padded_with_zeros()
    {
        var after = CardBuilder.From(McCardEditor.Import(McCard.Open((await Card()).Bytes), Save("NOVO", ("x", CardBuilder.Data(1500, 4))), false, Now));

        var chain = after.Chain(after.FileCluster("NOVO", "x"));
        Assert.All(after.Bytes.AsSpan(after.Abs(chain[1]) + 476, 548).ToArray(), x => Assert.Equal(0, x));
        // The folder: ".", "..", "x" and an unused half, zero.
        var dir = after.Chain(after.FolderCluster("NOVO"));
        Assert.All(after.Bytes.AsSpan(after.Abs(dir[1]) + 512, 512).ToArray(), x => Assert.Equal(0, x));
    }

    [Fact]
    public async Task Bad_blocks_and_reserved_clusters_are_never_used()
    {
        var b = await Card();
        b.SetU32(208, 6);   // block 6: absolute 48..55, among the first free ones
        var card = McCard.Open(b.Bytes);

        var image = McCardEditor.Import(card, Save("NOVO", ("x", CardBuilder.Data(30000, 5))), false, Now);

        var after = McCard.Open(image);
        foreach (var c in after.ClustersOf("NOVO"))
        {
            Assert.NotInRange(c + 41, 48, 55);
            Assert.True(c < card.Layout.UsableEnd);
        }
    }

    [Fact]
    public async Task Superblock_indirect_fat_and_backup_blocks_do_not_change()
    {
        var b = await Card(2);
        var image = McCardEditor.Import(McCard.Open(b.Bytes), Save("NOVO", ("x", CardBuilder.Data(9000, 6))), false, Now);

        Assert.Equal(b.Bytes[..(9 * 1024)], image[..(9 * 1024)]);                // superblock, erased clusters, indirect FAT
        Assert.Equal(b.Bytes[(1022 * 8 * 1024)..], image[(1022 * 8 * 1024)..]);  // the two backup blocks
    }

    [Fact]
    public async Task Exact_fit_works_and_one_cluster_less_is_card_full()
    {
        var card = McCard.Open((await Card()).Bytes);
        var free = card.FreeClusters;
        // Folder of one file: 2 clusters; the root ("." and "..") grows by one; the rest is data.
        var fits = Save("CHEIO", ("x", new byte[(free - 3) * 1024]));

        var image = McCardEditor.Import(card, fits, false, Now);
        Assert.Equal(0, McCard.Open(image).FreeClusters);

        var tooBig = Save("CHEIO", ("x", new byte[(free - 3) * 1024 + 1]));
        var e = Assert.Throws<MemoryCardException>(() => McCardEditor.Import(card, tooBig, false, Now));
        Assert.Equal(MemoryCardProblem.CardFull, e.Problem);
        Assert.Equal(free + 1, e.Needed);
        Assert.Equal(free, e.Available);
    }

    [Fact]
    public async Task Existing_save_needs_replace()
    {
        var card = McCard.Open((await Card(1)).Bytes);
        var e = Assert.Throws<MemoryCardException>(() => McCardEditor.Import(card, Save("BASLUS-20000S0", ("x", [1])), false, Now));
        Assert.Equal(MemoryCardProblem.SaveExists, e.Problem);
    }

    [Fact]
    public async Task Replace_frees_only_the_clusters_of_that_save()
    {
        var b = await Card(3);
        var card = McCard.Open(b.Bytes);
        var old = card.ClustersOf("BASLUS-20001S1").Count;
        var save = Save("BASLUS-20001S1", ("novo", [1, 2, 3]));

        var image = McCardEditor.Import(card, save, replace: true, Now);

        var after = CardBuilder.From(image);
        Assert.Equal(3, after.SaveNames().Count);
        AssertSaveIs(after, save);
        Assert.Throws<InvalidOperationException>(() => after.FileEntry("BASLUS-20001S1", "d1"));
        foreach (var folder in new[] { "BASLUS-20000S0", "BASLUS-20002S2" })
            Assert.Equal(b.ReadFile(folder, folder == "BASLUS-20000S0" ? "d0" : "d2"), after.ReadFile(folder, folder == "BASLUS-20000S0" ? "d0" : "d2"));
        Assert.Equal(card.FreeClusters + old - 3, McCard.Open(image).FreeClusters);
    }

    [Fact]
    public async Task Replace_with_an_empty_file_on_cluster_zero_keeps_the_root()
    {
        var b = await Card(1);
        b.AddSave("ALVO", [("vazio", []), ("x", [1])], CardBuilder.Made);
        b.SetU32(b.FileEntry("ALVO", "vazio") + 16, 0);   // 0 is the root: never to be freed
        var card = McCard.Open(b.Bytes);
        Assert.False(card.HasDamage);

        var image = McCardEditor.Import(card, Save("ALVO", ("y", [2])), replace: true, Now);

        var after = CardBuilder.From(image);
        Assert.True((after.Fat(0) & 0x80000000) != 0);
        var opened = McCard.Open(image);
        Assert.False(opened.HasDamage);
        Assert.Equal(["BASLUS-20000S0", "ALVO"], opened.Saves.Select(s => s.Folder));
    }

    [Fact]
    public async Task Replace_counts_the_space_of_the_old_save()
    {
        var b = await CardBuilder.NewAsync(8);
        var free = McCard.Open(b.Bytes).FreeClusters;
        b.AddSave("GRANDE", [("x", new byte[(free - 3) * 1024])], CardBuilder.Made);
        var card = McCard.Open(b.Bytes);
        Assert.Equal(0, card.FreeClusters);

        var image = McCardEditor.Import(card, Save("GRANDE", ("y", new byte[(free - 3) * 1024])), replace: true, Now);

        Assert.Equal(0, McCard.Open(image).FreeClusters);
        Assert.Equal(MemoryCardProblem.CardFull,
            Assert.Throws<MemoryCardException>(() => McCardEditor.Import(card, Save("OUTRO", ("z", [1])), false, Now)).Problem);
    }

    [Fact]
    public async Task Damaged_or_interrupted_card_is_refused()
    {
        var b = await Card(2);
        b.SetFat(b.FileCluster("BASLUS-20000S0", "d0"), 0x7FFFFFFF);
        Assert.Equal(MemoryCardProblem.HasDamagedSaves,
            Assert.Throws<MemoryCardException>(() => McCardEditor.Import(McCard.Open(b.Bytes), Save("N", ("x", [1])), false, Now)).Problem);

        var c = await Card(1);
        c.SetU32(1022 * 16 * 512, 5);
        Assert.Equal(MemoryCardProblem.InterruptedWrite,
            Assert.Throws<MemoryCardException>(() => McCardEditor.Import(McCard.Open(c.Bytes), Save("N", ("x", [1])), false, Now)).Problem);
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("..")]
    [InlineData("ação")]
    public async Task Bad_names_are_refused(string name)
    {
        var card = McCard.Open((await Card()).Bytes);
        Assert.Equal(MemoryCardProblem.SaveFileBadName,
            Assert.Throws<MemoryCardException>(() => McCardEditor.Import(card, Save(name, ("x", [1])), false, Now)).Problem);
        Assert.Equal(MemoryCardProblem.SaveFileBadName,
            Assert.Throws<MemoryCardException>(() => McCardEditor.Import(card, Save("OK", (name, [1])), false, Now)).Problem);
    }

    [Fact]
    public async Task Random_sequence_of_200_imports_and_replaces_keeps_every_save()
    {
        var random = new Random(20261217);
        var image = (await Card()).Bytes;
        var model = new Dictionary<string, McSaveData>();
        string[] names = ["BASLUS-10000A", "BASLUS-10001B", "BESLES-20000C", "BESLES-20001D", "BISLPS-30000E", "F", "G", "H", "I", "J", "K", "L"];
        int full = 0;
        for (int step = 0; step < 200; step++)
        {
            var folder = names[random.Next(names.Length)];
            var files = Enumerable.Range(0, random.Next(0, 5))
                .Select(i => ($"f{i}", CardBuilder.Data(random.Next(0, 4) == 0 ? 0 : random.Next(1, 600_000), random.Next())))
                .ToArray();
            var save = Save(folder, files);
            var card = McCard.Open(image);
            try
            {
                image = McCardEditor.Import(card, save, replace: model.ContainsKey(folder), Now);
                model[folder] = save;
            }
            catch (MemoryCardException e) when (e.Problem == MemoryCardProblem.CardFull)
            {
                full++;
            }

            var check = CardBuilder.From(image);
            Assert.Equal(model.Keys.Order(), check.SaveNames().Order());
            foreach (var s in model.Values) AssertSaveIs(check, s);
        }
        var final = McCard.Open(image);
        Assert.False(final.HasDamage);
        Assert.InRange(full, 1, 199);   // the card did fill up at some point, and most steps went in
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_loose_file_in_the_root_with_the_name_of_the_save_is_never_touched(bool replace)
    {
        var b = await Card(1);
        b.AddSave("ALVO", [("x", CardBuilder.Data(1000, 5))], CardBuilder.Made);
        var entry = b.RootEntry("ALVO");
        b.SetU16(entry, 0x8497);                          // the root entry is a file now, not a folder
        b.SetU32(entry + 4, 1000);
        b.SetU32(entry + 16, (uint)b.FileCluster("ALVO", "x"));
        var card = McCard.Open(b.Bytes);
        Assert.False(card.HasDamage);
        Assert.DoesNotContain(card.Saves, s => s.Folder == "ALVO");

        var e = Assert.Throws<MemoryCardException>(() => McCardEditor.Import(card, Save("ALVO", ("y", [1])), replace, Now));

        Assert.Equal(MemoryCardProblem.NameTakenByFile, e.Problem);
    }

    // ---- the check of the result: each part catches what the others do not ----

    private static async Task<(McCard Before, byte[] Image, McSaveData Save, CardBuilder After)> Imported()
    {
        var b = await Card(2);
        var card = McCard.Open(b.Bytes);
        var save = Save("NOVO", ("x", CardBuilder.Data(1500, 6)));
        var image = McCardEditor.Import(card, save, false, Now);
        McCardEditor.Verify(card, image, save, null);   // the untouched result passes
        return (card, image, save, CardBuilder.From(image));
    }

    private static void AssertRefused(McCard before, byte[] image, McSaveData save) =>
        Assert.Equal(MemoryCardProblem.CheckFailed, Assert.Throws<MemoryCardException>(() => McCardEditor.Verify(before, image, save, null)).Problem);

    [Fact]
    public async Task Check_catches_another_save_whose_entry_in_the_root_changed()
    {
        var (before, _, save, after) = await Imported();
        var entry = after.RootEntry("BASLUS-20000S0");
        after.Bytes[entry + 8] ^= 0x01;   // its creation date: not in the list, not in its own clusters
        AssertRefused(before, after.Bytes, save);
    }

    [Fact]
    public async Task Check_catches_a_changed_byte_past_the_end_of_another_save()
    {
        var (before, _, save, after) = await Imported();
        var chain = after.Chain(after.FileCluster("BASLUS-20000S0", "d0"));
        after.Bytes[after.Abs(chain[^1]) + 1023] ^= 0x01;   // padding of its last cluster: no file reads it
        AssertRefused(before, after.Bytes, save);
    }

    [Fact]
    public async Task Check_catches_a_changed_cluster_that_belongs_to_nobody_but_is_in_use()
    {
        var b = await Card(1);
        const int lost = 3000;
        b.SetFat(lost, 0xFFFFFFFF);                      // in use, end of chain, no entry points to it
        b.Bytes[b.Abs(lost)] = 0x42;
        var card = McCard.Open(b.Bytes);
        var save = Save("NOVO", ("x", [1]));
        var image = McCardEditor.Import(card, save, false, Now);
        image[b.Abs(lost)] = 0x43;
        AssertRefused(card, image, save);
    }

    [Fact]
    public async Task Check_catches_a_new_save_that_is_not_what_was_imported()
    {
        var (before, _, save, after) = await Imported();
        after.Bytes[after.Abs(after.FileCluster("NOVO", "x"))] ^= 0x01;
        AssertRefused(before, after.Bytes, save);
    }

    [Fact]
    public async Task Clusters_of_the_old_save_in_a_bad_block_are_not_used_again()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("ALVO", [("x", CardBuilder.Data(20_000, 2))], CardBuilder.Made);
        b.SetU32(208, 7);   // block 7: absolute clusters 56..63, inside the old save
        var card = McCard.Open(b.Bytes);
        Assert.False(card.HasDamage);
        Assert.Contains(card.ClustersOf("ALVO"), c => c + 41 is >= 56 and <= 63);

        var image = McCardEditor.Import(card, Save("ALVO", ("y", CardBuilder.Data(20_000, 3))), replace: true, Now);

        Assert.All(McCard.Open(image).ClustersOf("ALVO"), c => Assert.NotInRange(c + 41, 56, 63));
    }
}
