using System.Buffers.Binary;
using System.Text;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>The <c>.psu</c> (EMS) save file: a folder entry, "." and "..", then each file's entry and data padded to 1 KB.</summary>
public sealed class PsuFileTests
{
    private static McSaveData Sample() => new("BASLUS-20312GAME1", 0x8427, 11, 22, 0, [
        new McFile("icon.sys", 0x8497, 33, 44, 0, CardBuilder.Data(964, 1)),
        new McFile("vazio", 0x8497, 55, 66, 0, []),
        new McFile("dados", 0x8417, 77, 88, 5, CardBuilder.Data(2048, 2)),
    ]);

    private static string NameAt(byte[] b, int at) => Encoding.ASCII.GetString(b, at + 64, 32).TrimEnd('\0');

    [Fact]
    public void Written_file_has_the_layout_of_the_design()
    {
        var b = PsuFile.Write(Sample());

        Assert.Equal(0x8427, BinaryPrimitives.ReadUInt16LittleEndian(b));
        Assert.Equal(5u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4)));   // 3 files + 2
        Assert.Equal("BASLUS-20312GAME1", NameAt(b, 0));
        Assert.Equal(".", NameAt(b, 512));
        Assert.Equal("..", NameAt(b, 1024));
        Assert.Equal(0x8427, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(512)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(512 + 4)));
        Assert.Equal(22ul, BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(1024 + 24)));   // dates of the folder
        // icon.sys entry at 1536, data at 2048, padded to 1024 → next entry at 3072
        Assert.Equal("icon.sys", NameAt(b, 1536));
        Assert.Equal(964u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(1536 + 4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(1536 + 16)));   // cluster means nothing here
        Assert.All(b[(2048 + 964)..3072], x => Assert.Equal(0, x));
        Assert.Equal("vazio", NameAt(b, 3072));
        Assert.Equal("dados", NameAt(b, 3584));
        Assert.Equal(4096 + 2048, b.Length);
    }

    [Fact]
    public void Round_trip_keeps_names_modes_dates_and_bytes()
    {
        var save = Sample();
        Assert.True(PsuFile.Read(PsuFile.Write(save)).SameAs(save));
    }

    [Fact]
    public void Padding_may_be_ff()
    {
        var b = PsuFile.Write(Sample());
        b.AsSpan(2048 + 964, 1024 - 964).Fill(0xFF);
        Assert.True(PsuFile.Read(b).SameAs(Sample()));
    }

    [Fact]
    public void Missing_padding_is_accepted_only_in_the_last_file()
    {
        var save = new McSaveData("A", 0x8427, 0, 0, 0, [new McFile("x", 0x8497, 0, 0, 0, [1, 2, 3]), new McFile("y", 0x8497, 0, 0, 0, [4, 5])]);
        var b = PsuFile.Write(save);
        var cut = b[..(b.Length - 1022)];                 // last file without its padding
        Assert.True(PsuFile.Read(cut).SameAs(save));

        // The first file without its padding: the second entry lands in the middle of nowhere.
        var noPad = new List<byte>(b[..(1536 + 512 + 3)]);
        noPad.AddRange(b[(1536 + 512 + 1024)..]);
        Assert.Equal(MemoryCardProblem.SaveFileDamaged, Assert.Throws<MemoryCardException>(() => PsuFile.Read(noPad.ToArray())).Problem);
    }

    [Fact]
    public void Cut_data_is_damaged()
    {
        var b = PsuFile.Write(Sample());
        Assert.Equal(MemoryCardProblem.SaveFileDamaged, Assert.Throws<MemoryCardException>(() => PsuFile.Read(b[..5000])).Problem);
    }

    [Fact]
    public void Count_bigger_than_the_file_is_damaged_without_allocating()
    {
        var b = PsuFile.Write(Sample());
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), 0xFFFFFFFF);
        Assert.Equal(MemoryCardProblem.SaveFileDamaged, Assert.Throws<MemoryCardException>(() => PsuFile.Read(b)).Problem);

        b = PsuFile.Write(Sample());
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(1536 + 4), 0x7FFFFFFF);   // a file length far past the end
        Assert.Equal(MemoryCardProblem.SaveFileDamaged, Assert.Throws<MemoryCardException>(() => PsuFile.Read(b)).Problem);
    }

    [Fact]
    public void Folder_entry_inside_is_refused()
    {
        var b = PsuFile.Write(Sample());
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(3072), 0x8427);
        Assert.Equal(MemoryCardProblem.SaveHasFolders, Assert.Throws<MemoryCardException>(() => PsuFile.Read(b)).Problem);
    }

    [Theory]
    [InlineData("../x", "a")]
    [InlineData("a/b", "a")]
    [InlineData("", "a")]
    [InlineData("A", "a/b")]
    [InlineData("A", "..")]
    [InlineData("A", "")]
    [InlineData("A", "repetido")]
    public void Bad_folder_or_file_name_is_refused(string folder, string file)
    {
        var second = file == "repetido" ? "repetido" : "outro";
        var save = new McSaveData(folder, 0x8427, 0, 0, 0, [new McFile(file, 0x8497, 0, 0, 0, [1]), new McFile(second, 0x8497, 0, 0, 0, [2])]);
        var b = PsuFile.Write(save);
        Assert.Equal(MemoryCardProblem.SaveFileBadName, Assert.Throws<MemoryCardException>(() => PsuFile.Read(b)).Problem);
    }

    [Fact]
    public void Random_bytes_are_not_a_psu()
    {
        Assert.False(PsuFile.LooksLikePsu(CardBuilder.Data(4096, 9)));
        Assert.Equal(MemoryCardProblem.SaveFileUnknown, Assert.Throws<MemoryCardException>(() => PsuFile.Read(CardBuilder.Data(4096, 9))).Problem);
        Assert.Equal(MemoryCardProblem.SaveFileUnknown, Assert.Throws<MemoryCardException>(() => PsuFile.Read(new byte[100])).Problem);
        Assert.True(PsuFile.LooksLikePsu(PsuFile.Write(Sample())));
    }

    [Fact]
    public void Deleted_entry_inside_is_damaged()
    {
        var b = PsuFile.Write(Sample());
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(3072), 0x0497);   // "vazio" without 0x8000: not something a PSU holds
        Assert.Equal(MemoryCardProblem.SaveFileDamaged, Assert.Throws<MemoryCardException>(() => PsuFile.Read(b)).Problem);
    }

    [Fact]
    public void Each_file_is_padded_with_zeros_to_a_whole_kilobyte()
    {
        byte[] Ones(int n) => Enumerable.Repeat((byte)0xEE, n).ToArray();
        var save = new McSaveData("PAD", 0x8427, 1, 2, 0,
            [new McFile("a", 0x8497, 1, 2, 0, Ones(1)), new McFile("b", 0x8497, 1, 2, 0, Ones(1024)), new McFile("c", 0x8497, 1, 2, 0, Ones(1025))]);

        var b = PsuFile.Write(save);

        Assert.Equal(3 * 512 + (512 + 1024) + (512 + 1024) + (512 + 2048), b.Length);
        int a = 3 * 512 + 512, bb = a + 1024 + 512, c = bb + 1024 + 512;
        Assert.Equal("b", McEntry.Read(b.AsSpan(a + 1024)).Name);
        Assert.Equal("c", McEntry.Read(b.AsSpan(bb + 1024)).Name);
        Assert.All(b[(a + 1)..(a + 1024)], x => Assert.Equal(0, x));
        Assert.All(b[(c + 1025)..], x => Assert.Equal(0, x));
        Assert.True(PsuFile.Read(b).SameAs(save));
    }
}
