using System.Security.Cryptography;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>Cards spoiled on purpose: the right refusal, no hang, no big allocation, and the bytes untouched.</summary>
public sealed class McCardDamageTests
{
    private static MemoryCardProblem Refused(byte[] image)
    {
        var hash = SHA256.HashData(image);
        var e = Assert.Throws<MemoryCardException>(() => McCard.Open(image));
        Assert.Equal(hash, SHA256.HashData(image));
        return e.Problem;
    }

    private static async Task<CardBuilder> WithTwoSaves()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("x", CardBuilder.Data(3000, 1))], CardBuilder.Made);
        b.AddSave("B", [("y", CardBuilder.Data(3000, 2))], CardBuilder.Made);
        return b;
    }

    [Fact]
    public async Task Cut_file_is_size_mismatch()
    {
        var b = await CardBuilder.NewAsync(8);
        Assert.Equal(MemoryCardProblem.SizeMismatch, Refused(b.Bytes[..(b.Bytes.Length - 1024)]));
    }

    [Fact]
    public void All_ff_is_not_formatted()
    {
        var image = new byte[8 * 1024 * 1024];
        Array.Fill(image, (byte)0xFF);
        Assert.Equal(MemoryCardProblem.NotFormatted, Refused(image));
    }

    [Fact]
    public void Ps1_card_size_is_recognized() => Assert.Equal(MemoryCardProblem.Ps1Card, Refused(new byte[131072]));

    [Fact]
    public void Other_content_is_not_a_memory_card()
    {
        Assert.Equal(MemoryCardProblem.NotAMemoryCard, Refused(CardBuilder.Data(1024 * 1024, 5)));
        Assert.Equal(MemoryCardProblem.NotAMemoryCard, Refused(new byte[10]));
    }

    [Fact]
    public void Bigger_than_64_mb_with_ecc_is_refused_by_size() =>
        Assert.Equal(MemoryCardProblem.UnsupportedSize, Refused(new byte[McCard.MaxFileBytes + 1]));

    [Theory]
    [InlineData(337, 0x3B)]   // erase-zero flag
    [InlineData(40, 1024)]    // page size
    [InlineData(42, 4)]       // pages per cluster
    [InlineData(336, 1)]      // card type
    public async Task Erase_zero_flag_and_odd_geometry_are_unsupported(int offset, int value)
    {
        var b = await CardBuilder.NewAsync(8);
        if (offset >= 336) b.Bytes[offset] = (byte)value; else b.SetU16(offset, (ushort)value);
        Assert.Equal(MemoryCardProblem.UnsupportedLayout, Refused(b.Bytes));
    }

    [Fact]
    public async Task Odd_cluster_count_is_unsupported_size()
    {
        var b = await CardBuilder.NewAsync(8);
        b.SetU32(48, 8000);
        Assert.Equal(MemoryCardProblem.UnsupportedSize, Refused(b.Bytes));
    }

    [Theory]
    [InlineData(52, 9000u)]          // alloc_offset out of the card
    [InlineData(56, 8200u)]          // alloc_end over the backup blocks
    [InlineData(64, 5000u)]          // backup block out of the card
    [InlineData(80, 0u)]             // indirect FAT on the superblock
    [InlineData(80, 41u)]            // indirect FAT at alloc_offset
    [InlineData(-1, 0u)]             // FAT cluster pointing to the superblock
    [InlineData(-2, 8u)]             // FAT cluster repeated (the indirect one)
    public async Task Alloc_offset_fat_or_backup_out_of_the_card_is_card_damaged(int offset, uint value)
    {
        var b = await CardBuilder.NewAsync(8);
        if (offset >= 0) b.SetU32(offset, value);
        else b.SetU32(8 * 1024 + (offset == -1 ? 0 : 4), value);
        Assert.Equal(MemoryCardProblem.CardDamaged, Refused(b.Bytes));
    }

    [Fact]
    public async Task Root_without_dot_dot_is_card_damaged()
    {
        var b = await CardBuilder.NewAsync(8);
        b.SetU16(b.Abs(0) + 512, 0);
        Assert.Equal(MemoryCardProblem.CardDamaged, Refused(b.Bytes));
    }

    [Fact]
    public async Task Root_chain_in_a_cycle_is_card_damaged()
    {
        var b = await CardBuilder.NewAsync(8);
        for (int i = 0; i < 5; i++) b.AddSave($"S{i}", [("x", [1])], CardBuilder.Made);
        var chain = b.Chain(0);
        b.SetFat(chain[^1], 0x80000000u);   // last root cluster back to the first
        Assert.Equal(MemoryCardProblem.CardDamaged, Refused(b.Bytes));
    }

    [Fact]
    public async Task Huge_root_length_is_damage_without_allocating()
    {
        var b = await CardBuilder.NewAsync(8);
        b.SetU32(b.Abs(0) + 4, 0xFFFFFFFF);
        Assert.Equal(MemoryCardProblem.CardDamaged, Refused(b.Bytes));
    }

    private static McCard OpenedWithDamage(CardBuilder b, string damaged)
    {
        var card = McCard.Open(b.Bytes);
        Assert.True(card.HasDamage);
        Assert.True(card.Saves.Single(s => s.Folder == damaged).Damaged);
        Assert.Equal(MemoryCardProblem.SaveDamaged, Assert.Throws<MemoryCardException>(() => card.ReadSave(damaged)).Problem);
        return card;
    }

    [Fact]
    public async Task Cycle_marks_only_that_save()
    {
        var b = await WithTwoSaves();
        var x = b.Chain(b.FileCluster("A", "x"));
        b.SetFat(x[^1], 0x80000000u | (uint)x[0]);

        var card = OpenedWithDamage(b, "A");

        Assert.False(card.Saves.Single(s => s.Folder == "B").Damaged);
        Assert.Equal(CardBuilder.Data(3000, 2), card.ReadSave("B").Files[0].Data);
    }

    [Fact]
    public async Task Cluster_out_of_range_marks_only_that_save()
    {
        var b = await WithTwoSaves();
        b.SetFat(b.FileCluster("A", "x"), 0x80000000u | 9000);

        var card = OpenedWithDamage(b, "A");
        Assert.False(card.Saves.Single(s => s.Folder == "B").Damaged);
    }

    [Theory]
    [InlineData(0x7FFFFFFFu)]
    [InlineData(0xFFFFFFFDu)]
    public async Task Free_or_bad_cluster_in_the_chain_marks_that_save(uint value)
    {
        var b = await WithTwoSaves();
        var x = b.Chain(b.FileCluster("A", "x"));
        b.SetFat(x[1], value);

        OpenedWithDamage(b, "A");
    }

    [Fact]
    public async Task Short_chain_marks_that_save()
    {
        var b = await WithTwoSaves();
        b.SetFat(b.FileCluster("A", "x"), 0xFFFFFFFF);   // 3000 bytes need 3 clusters

        OpenedWithDamage(b, "A");
    }

    [Fact]
    public async Task Two_saves_on_one_cluster_are_both_damaged()
    {
        var b = await WithTwoSaves();
        b.SetU32(b.FileEntry("B", "y") + 16, (uint)b.FileCluster("A", "x"));

        var card = OpenedWithDamage(b, "A");
        Assert.True(card.Saves.Single(s => s.Folder == "B").Damaged);
    }

    [Fact]
    public async Task Huge_length_is_damage_without_allocating()
    {
        var b = await WithTwoSaves();
        b.SetU32(b.FileEntry("A", "x") + 4, 0xFFFFFFFF);
        b.SetU32(b.RootEntry("B") + 4, 0x7FFFFFFF);   // folder with absurd number of entries

        var card = OpenedWithDamage(b, "A");
        Assert.True(card.Saves.Single(s => s.Folder == "B").Damaged);
    }

    [Fact]
    public async Task Save_pointing_into_the_root_is_damaged()
    {
        var b = await WithTwoSaves();
        b.SetU32(b.FileEntry("A", "x") + 16, 0);
        OpenedWithDamage(b, "A");
    }

    [Fact]
    public async Task Same_folder_twice_marks_both()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("x", [1])], CardBuilder.Made);
        b.AddSave("A", [("x", [2])], CardBuilder.Made);

        var card = McCard.Open(b.Bytes);
        Assert.All(card.Saves, s => Assert.True(s.Damaged));
    }

    [Fact]
    public async Task Folder_inside_a_save_is_listed_and_not_read()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("A", [("x", [1]), ("sub", [])], CardBuilder.Made);
        // Turn the empty "sub" file into a folder made of its own two-entry cluster.
        var sub = b.FileEntry("A", "sub");
        b.AddSave("TMP", [("y", [2])], CardBuilder.Made);   // borrow a folder cluster from a throw-away save
        var tmpDir = b.Chain(b.FolderCluster("TMP"));
        var y = b.FileCluster("TMP", "y");
        b.SetU16(b.RootEntry("TMP"), 0x0427);                 // TMP gone; its first folder cluster ("." and "..") is reused below
        b.SetU16(sub, 0x8427);
        b.SetU32(sub + 4, 2);
        b.SetU32(sub + 16, (uint)tmpDir[0]);
        b.SetFat(tmpDir[0], 0xFFFFFFFF);
        b.SetFat(tmpDir[1], 0x7FFFFFFF);
        b.SetFat(y, 0x7FFFFFFF);

        var card = McCard.Open(b.Bytes);

        var save = Assert.Single(card.Saves);
        Assert.True(save.HasFolders);
        Assert.False(save.Damaged);
        Assert.Equal(MemoryCardProblem.SaveHasFolders, Assert.Throws<MemoryCardException>(() => card.ReadSave("A")).Problem);
    }
}
