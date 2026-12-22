using System.Security.Cryptography;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>Opening and listing a card made by the program (VmcImage) and filled by the test's own writer.</summary>
public sealed class McCardTests
{
    [Theory]
    [InlineData(8, 8001)]
    [InlineData(16, 16001)]
    [InlineData(32, 32001)]
    [InlineData(64, 65001)]
    public async Task Empty_card_of_the_program_opens(int mb, int usable)
    {
        var card = McCard.Open((await CardBuilder.NewAsync(mb)).Bytes);

        Assert.Empty(card.Saves);
        Assert.Equal(usable, card.Layout.UsableClusters);
        Assert.Equal(usable - 1, card.FreeClusters);
        Assert.Equal(mb, card.SizeMb);
        Assert.False(card.IsInterrupted);
        Assert.False(card.HasDamage);
    }

    [Theory]
    [InlineData(8, 41, 8135, 9, 40)]
    [InlineData(16, 73, 16295, 9, 72)]
    [InlineData(32, 137, 32615, 9, 136)]
    [InlineData(64, 265, 65255, 9, 264)]
    public async Task Layout_matches_the_table_of_the_design(int mb, int allocOffset, int allocEnd, int firstFat, int lastFat)
    {
        var card = McCard.Open((await CardBuilder.NewAsync(mb)).Bytes);

        Assert.Equal(mb * 1024, card.Layout.Clusters);
        Assert.Equal(allocOffset, card.Layout.AllocOffset);
        Assert.Equal(allocEnd, card.Layout.AllocEnd);
        Assert.Equal([8], card.Layout.IndirectClusters);
        Assert.Equal(mb * 128 - 1, card.Layout.BackupBlock1);
        Assert.Equal(mb * 128 - 2, card.Layout.BackupBlock2);
        // The FAT reserved goes up to lastFat; the clusters needed to cover alloc_end are the ones read (64 MB leaves one erased).
        Assert.Equal(lastFat + 1, allocOffset);
        Assert.InRange(card.Layout.FatClusters, lastFat - firstFat, lastFat - firstFat + 1);
        var used = card.UsedClusters;
        Assert.Contains(firstFat, used);
        Assert.Contains(firstFat + card.Layout.FatClusters - 1, used);
    }

    [Fact]
    public async Task Lists_name_size_date_and_code()
    {
        var b = await CardBuilder.NewAsync(8);
        var when = new DateTimeOffset(2025, 3, 4, 10, 20, 30, TimeSpan.Zero);
        b.AddSave("BASLUS-20312TESTE1", [("icon.sys", CardBuilder.Icon("Jogo", "Teste")), ("dados", CardBuilder.Data(3000, 1))], when);

        var save = Assert.Single(McCard.Open(b.Bytes).Saves);

        Assert.Equal("BASLUS-20312TESTE1", save.Folder);
        Assert.Equal("SLUS_203.12", save.Code?.Value);
        Assert.Equal("Jogo Teste", save.Title);
        Assert.Equal(2, save.FileCount);
        Assert.Equal(1 + 1 + 3 + 1, save.SizeKb);   // 2 for the folder (4 entries), 1 icon, 3 data
        Assert.Equal(when, save.Modified);
        Assert.False(save.Damaged);
        Assert.False(save.HasFolders);
    }

    [Fact]
    public async Task Folder_without_a_code_has_no_code()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("MEUSAVE", [("a", [1])], CardBuilder.Made);

        Assert.Null(Assert.Single(McCard.Open(b.Bytes).Saves).Code);
    }

    [Fact]
    public async Task Reads_files_of_0_1_1023_1024_1025_and_300000_bytes()
    {
        var b = await CardBuilder.NewAsync(8);
        int[] sizes = [0, 1, 1023, 1024, 1025, 300000];
        var files = sizes.Select((s, i) => ($"f{i}", CardBuilder.Data(s, i))).ToArray();
        b.AddSave("BESLES-12345X", files, CardBuilder.Made);

        var data = McCard.Open(b.Bytes).ReadSave("BESLES-12345X");

        Assert.Equal(files.Length, data.Files.Count);
        for (int i = 0; i < files.Length; i++)
        {
            Assert.Equal(files[i].Item1, data.Files[i].Name);
            Assert.Equal(files[i].Item2, data.Files[i].Data);
            Assert.Equal((ushort)0x8497, data.Files[i].Mode);
        }
        Assert.Equal((ushort)0x8427, data.Mode);
    }

    [Fact]
    public async Task Follows_a_chain_that_is_out_of_order()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("x", CardBuilder.Data(3 * 1024, 7))], CardBuilder.Made);
        var first = b.FileCluster("A", "x");
        var chain = b.Chain(first);
        // Move the middle cluster far away: copy its bytes and relink.
        const int far = 5000;
        b.Bytes.AsSpan(b.Abs(chain[1]), 1024).CopyTo(b.Bytes.AsSpan(b.Abs(far)));
        b.SetFat(first, 0x80000000u | far);
        b.SetFat(far, 0x80000000u | (uint)chain[2]);
        b.SetFat(chain[1], 0x7FFFFFFF);

        Assert.Equal(CardBuilder.Data(3 * 1024, 7), McCard.Open(b.Bytes).ReadSave("A").Files[0].Data);
    }

    [Fact]
    public async Task Deleted_saves_do_not_appear()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("x", [1, 2])], CardBuilder.Made);
        b.AddSave("B", [("x", [3])], CardBuilder.Made);
        var before = McCard.Open(b.Bytes).FreeClusters;
        b.DeleteSave("A");

        var card = McCard.Open(b.Bytes);

        Assert.Equal(["B"], card.Saves.Select(s => s.Folder));
        Assert.Equal(before + 3, card.FreeClusters);
    }

    [Fact]
    public async Task Root_with_many_clusters_is_read()
    {
        var b = await CardBuilder.NewAsync(8);
        for (int i = 0; i < 40; i++) b.AddSave($"S{i:00}", [("x", [(byte)i])], CardBuilder.Made);

        var card = McCard.Open(b.Bytes);

        Assert.Equal(40, card.Saves.Count);
        Assert.Equal(21, card.RootClusters.Count);
        Assert.Equal(new byte[] { 39 }, card.ReadSave("S39").Files[0].Data);
    }

    [Fact]
    public async Task Full_fat_beyond_the_first_cluster_is_read()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("x", CardBuilder.Data(400 * 1024, 3))], CardBuilder.Made);   // clusters past 256

        Assert.True(b.Chain(b.FileCluster("A", "x")).Max() > 256);
        Assert.Equal(CardBuilder.Data(400 * 1024, 3), McCard.Open(b.Bytes).ReadSave("A").Files[0].Data);
    }

    [Fact]
    public async Task Unused_ifc_entries_may_be_zero()
    {
        var b = await CardBuilder.NewAsync(8);
        for (int i = 1; i < 32; i++) b.SetU32(80 + i * 4, 0);

        Assert.Empty(McCard.Open(b.Bytes).Saves);
    }

    [Fact]
    public async Task Bad_blocks_do_not_count_as_free()
    {
        var b = await CardBuilder.NewAsync(8);
        var free = McCard.Open(b.Bytes).FreeClusters;
        b.SetU32(208, 100);   // block 100: clusters 800..807, all inside the usable area

        var card = McCard.Open(b.Bytes);

        Assert.Equal(8001, card.Layout.UsableClusters);
        Assert.Equal(free, card.FreeClusters);   // 8 bad ones out, the limit moves 8 further
        Assert.False(card.IsFree(800 - 41));
    }

    [Fact]
    public async Task Lost_clusters_are_not_free_and_not_damage()
    {
        var b = await CardBuilder.NewAsync(8);
        var free = McCard.Open(b.Bytes).FreeClusters;
        b.SetFat(100, 0xFFFFFFFF);

        var card = McCard.Open(b.Bytes);

        Assert.Equal(free - 1, card.FreeClusters);
        Assert.False(card.HasDamage);
        Assert.Equal(-1, card.Owner(100));
    }

    [Fact]
    public async Task Empty_file_never_follows_its_cluster_field()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("vazio", []), ("x", [9])], CardBuilder.Made);
        b.SetU32(b.FileEntry("A", "vazio") + 16, 0);   // some tools write 0: that is the root

        var card = McCard.Open(b.Bytes);

        Assert.False(card.HasDamage);
        Assert.Empty(card.ReadSave("A").Files[0].Data);
        Assert.DoesNotContain(0, card.ClustersOf("A"));
        Assert.Equal(0, card.Owner(0));
    }

    [Fact]
    public async Task Interrupted_write_is_noticed()
    {
        var b = await CardBuilder.NewAsync(8);
        var backup2 = 1022 * 16 * 512;
        b.SetU32(backup2, 200);
        b.SetU32(backup2 + 512, 200);

        var card = McCard.Open(b.Bytes);

        Assert.True(card.IsInterrupted);
    }

    [Fact]
    public async Task Opening_does_not_change_the_bytes()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("x", CardBuilder.Data(5000, 2))], CardBuilder.Made);
        var hash = SHA256.HashData(b.Bytes);

        var card = McCard.Open(b.Bytes);
        _ = card.ReadSave("A");
        _ = card.FreeClusters;

        Assert.Equal(hash, SHA256.HashData(b.Bytes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Interrupted_write_is_noticed_on_either_page_of_the_backup_block(int page)
    {
        var b = await CardBuilder.NewAsync(8);
        b.SetU32(1022 * 16 * 512 + page * 512, 200);
        Assert.True(McCard.Open(b.Bytes).IsInterrupted);
    }
}
