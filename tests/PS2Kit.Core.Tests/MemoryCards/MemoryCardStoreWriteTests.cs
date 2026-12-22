using PS2Kit.Core.Client;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.Core.Tests.MemoryCards;

/// <summary>
/// Importing a save into a card of the stick and going back to the previous card, with a failure forced at each step.
/// The rule under test: the card that was there is never lost; at worst it waits under another name that the window offers back.
/// </summary>
public sealed class MemoryCardStoreWriteTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-mcw-" + Guid.NewGuid().ToString("N"));
    private readonly string _pc;
    private Func<string, int> _extents = _ => 1;
    private long _free = long.MaxValue;

    public MemoryCardStoreWriteTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "VMC"));
        _pc = Path.Combine(_root, "pc");
        Directory.CreateDirectory(_pc);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string Bin => Path.Combine(_root, "VMC", "Cartao.bin");
    private string Previous => Bin + ".anterior";
    private string Part => Bin + ".part";
    private string Swap => Bin + ".troca";

    private MemoryCardStore Store(Action<StoreStep>? onStep = null) =>
        new(p => _extents(p), _ => _free, () => CardBuilder.Made) { OnStep = onStep };

    private async Task<byte[]> PutCard()
    {
        var b = await CardBuilder.NewAsync(8);
        b.AddSave("BASLUS-20312GAME1", [("icon.sys", CardBuilder.Icon("Jogo", "Um")), ("dados", CardBuilder.Data(5000, 1))], CardBuilder.Made);
        await File.WriteAllBytesAsync(Bin, b.Bytes);
        return b.Bytes;
    }

    private string PutSave(string folder = "BESLES-50000NOVO", int size = 4000)
    {
        var save = new McSaveData(folder, 0x8427, 1, 2, 0, [new McFile("icon.sys", 0x8497, 1, 2, 0, CardBuilder.Icon("Novo", "")), new McFile("x", 0x8497, 1, 2, 0, CardBuilder.Data(size, 9))]);
        var path = Path.Combine(_pc, folder + ".psu");
        File.WriteAllBytes(path, PsuFile.Write(save));
        return path;
    }

    private string[] Stuck() => Store().CardsToRecover(_root).Select(c => c.Name).ToArray();

    private string Fingerprint() => Store().Open(_root, "Cartao").Fingerprint;

    private string[] VmcFiles() => Directory.GetFiles(Path.Combine(_root, "VMC")).Select(Path.GetFileName).Order().ToArray()!;

    [Fact]
    public async Task Import_replaces_the_card_and_keeps_the_old_one()
    {
        var old = await PutCard();
        var save = PutSave();

        await Store().ImportAsync(_root, "Cartao", Fingerprint(), save, replace: false, CancellationToken.None);

        var now = CardBuilder.From(await File.ReadAllBytesAsync(Bin));
        Assert.Equal(CardBuilder.Data(4000, 9), now.ReadFile("BESLES-50000NOVO", "x"));
        Assert.Equal(CardBuilder.Data(5000, 1), now.ReadFile("BASLUS-20312GAME1", "dados"));
        Assert.Equal(old, await File.ReadAllBytesAsync(Previous));
        Assert.Equal(["Cartao.bin", "Cartao.bin.anterior"], VmcFiles());
        Assert.NotNull(Store().Open(_root, "Cartao").PreviousDate);
        Assert.Empty(Stuck());
    }

    [Fact]
    public async Task Second_import_keeps_only_the_last_old_card()
    {
        await PutCard();
        await Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave("PRIMEIRO"), false, CancellationToken.None);
        var afterFirst = await File.ReadAllBytesAsync(Bin);

        await Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave("SEGUNDO"), false, CancellationToken.None);

        Assert.Equal(afterFirst, await File.ReadAllBytesAsync(Previous));
        Assert.Equal(["Cartao.bin", "Cartao.bin.anterior"], VmcFiles());
    }

    [Fact]
    public async Task Replacing_a_save_asks_for_replace()
    {
        await PutCard();
        var save = PutSave("BASLUS-20312GAME1");

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().ImportAsync(_root, "Cartao", Fingerprint(), save, false, CancellationToken.None));
        Assert.Equal(MemoryCardProblem.SaveExists, e.Problem);
        Assert.Equal(["Cartao.bin"], VmcFiles());

        await Store().ImportAsync(_root, "Cartao", Fingerprint(), save, true, CancellationToken.None);
        Assert.Equal(CardBuilder.Data(4000, 9), CardBuilder.From(await File.ReadAllBytesAsync(Bin)).ReadFile("BASLUS-20312GAME1", "x"));
    }

    [Fact]
    public async Task Fragmented_new_card_is_refused_and_the_old_stays()
    {
        var old = await PutCard();
        _extents = p => p.EndsWith(".part", StringComparison.OrdinalIgnoreCase) ? 2 : 1;

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.Fragmented, e.Problem);
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public async Task Without_space_nothing_is_written()
    {
        var old = await PutCard();
        var fingerprint = Fingerprint();
        _free = 10L * 1024 * 1024;

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().ImportAsync(_root, "Cartao", fingerprint, PutSave(), false, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.StickFull, e.Problem);
        Assert.Equal(24, e.Needed);   // 8 MB of card + 16 MB to spare
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public async Task Card_changed_since_it_was_opened_is_refused()
    {
        var old = await PutCard();

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().ImportAsync(_root, "Cartao", "outro", PutSave(), false, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.CardChanged, e.Problem);
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public async Task Card_changed_during_the_write_is_refused()
    {
        await PutCard();
        var fingerprint = Fingerprint();
        byte[]? changed = null;
        var store = Store(step =>
        {
            if (step != StoreStep.BeforeSwap) return;
            changed = File.ReadAllBytes(Bin);
            changed[^1] ^= 1;   // the PS2 (or another program) wrote the card meanwhile
            File.WriteAllBytes(Bin, changed);
        });

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => store.ImportAsync(_root, "Cartao", fingerprint, PutSave(), false, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.CardChanged, e.Problem);
        Assert.Equal(changed, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Theory]
    [InlineData(nameof(StoreStep.Written))]
    [InlineData(nameof(StoreStep.ReadBack))]
    [InlineData(nameof(StoreStep.BeforeSwap))]
    [InlineData(nameof(StoreStep.PreviousAside))]
    [InlineData(nameof(StoreStep.OldMoved))]
    [InlineData(nameof(StoreStep.NewMoved))]
    [InlineData(nameof(StoreStep.NewChecked))]
    public async Task Failure_at_each_step_puts_both_cards_back(string step)
    {
        var failAt = Enum.Parse<StoreStep>(step);
        var old = await PutCard();
        var kept = CardBuilder.Data(4096, 77);   // the card kept by an earlier import
        await File.WriteAllBytesAsync(Previous, kept);
        var store = Store(step => { if (step == failAt) throw new IOException("falha forçada"); });

        await Assert.ThrowsAsync<MemoryCardException>(() => store.ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None));

        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(kept, await File.ReadAllBytesAsync(Previous));   // the kept card is only dropped after the new one is in place
        Assert.Equal(["Cartao.bin", "Cartao.bin.anterior"], VmcFiles());
        Assert.Empty(Stuck());
    }

    [Theory]
    [InlineData(nameof(StoreStep.PreviousAside))]
    [InlineData(nameof(StoreStep.OldMoved))]
    [InlineData(nameof(StoreStep.NewMoved))]
    [InlineData(nameof(StoreStep.NewChecked))]
    public async Task Power_cut_at_each_rename_loses_no_card_and_the_window_finishes_it(string step)
    {
        var failAt = Enum.Parse<StoreStep>(step);
        var old = await PutCard();
        var kept = CardBuilder.Data(4096, 77);
        await File.WriteAllBytesAsync(Previous, kept);
        var fingerprint = Fingerprint();
        // A power cut: nothing after this point runs, not even the undo.
        var store = Store(step => { if (step == failAt) throw new OutOfMemoryException("energia caiu"); });
        store.UndoOnFailure = false;

        await Assert.ThrowsAsync<OutOfMemoryException>(() => store.ImportAsync(_root, "Cartao", fingerprint, PutSave(), false, CancellationToken.None));
        var contents = AllContents();
        Assert.Contains(old, contents, ByteComparer);
        Assert.Contains(kept, contents, ByteComparer);

        if (Stuck().Length > 0) Store().RestorePrevious(_root, "Cartao");

        Assert.False(File.Exists(Swap));
        Assert.True(File.Exists(Bin));
        Assert.Empty(Stuck());
        var after = AllContents();
        Assert.Contains(old, after, ByteComparer);
        Assert.Contains(kept, after, ByteComparer);
    }

    private static readonly IEqualityComparer<byte[]> ByteComparer = EqualityComparer<byte[]>.Create((a, b) => a!.AsSpan().SequenceEqual(b), a => a.Length);

    private byte[][] AllContents() =>
        Directory.GetFiles(Path.Combine(_root, "VMC")).Where(f => !f.EndsWith(".part")).Select(File.ReadAllBytes).ToArray();

    [Fact]
    public async Task Power_cut_between_the_two_renames_is_offered_back()
    {
        var old = await PutCard();
        // What a power cut after ".bin → .bin.anterior" leaves: no cleanup ran.
        var store = Store(step => { if (step == StoreStep.OldMoved) throw new OutOfMemoryException("energia caiu"); });
        store.UndoOnFailure = false;
        await Assert.ThrowsAsync<OutOfMemoryException>(() => store.ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None));
        TryDeletePart();

        Assert.Equal(["Cartao"], Stuck());
        Assert.Empty(new VmcStore(_ => 1).List(_root));

        Store().RestorePrevious(_root, "Cartao");

        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Empty(Stuck());
    }

    private void TryDeletePart()
    {
        if (File.Exists(Part)) File.Delete(Part);
    }

    [Fact]
    public async Task Wrong_read_back_keeps_the_old_card()
    {
        var old = await PutCard();
        var store = Store(step =>
        {
            if (step != StoreStep.Written) return;
            using var fs = new FileStream(Part, FileMode.Open, FileAccess.ReadWrite);
            fs.Position = 5000;
            fs.WriteByte(0x5A);   // what the stick gives back is not what was written
        });

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => store.ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.ReadBackFailed, e.Problem);
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public async Task Cancel_removes_the_part()
    {
        var old = await PutCard();
        using var cts = new CancellationTokenSource();
        var store = Store(step => { if (step == StoreStep.Written) cts.Cancel(); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, cts.Token));

        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public async Task A_part_left_by_a_crash_is_replaced_not_kept()
    {
        await PutCard();
        await File.WriteAllTextAsync(Part, "sobra de uma gravação antiga");

        await Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None);

        Assert.Equal(["Cartao.bin", "Cartao.bin.anterior"], VmcFiles());
    }

    [Fact]
    public async Task Restore_swaps_and_a_second_restore_swaps_back()
    {
        var old = await PutCard();
        await Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None);
        var imported = await File.ReadAllBytesAsync(Bin);

        Store().RestorePrevious(_root, "Cartao");
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(imported, await File.ReadAllBytesAsync(Previous));

        Store().RestorePrevious(_root, "Cartao");
        Assert.Equal(imported, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(old, await File.ReadAllBytesAsync(Previous));
        Assert.Equal(["Cartao.bin", "Cartao.bin.anterior"], VmcFiles());
    }

    [Fact]
    public async Task Restore_without_a_bin_recovers_it()
    {
        var old = await PutCard();
        File.Move(Bin, Previous);

        Store().RestorePrevious(_root, "Cartao");

        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public async Task Restore_without_previous_says_so()
    {
        var old = await PutCard();
        var e = Assert.Throws<MemoryCardException>(() => Store().RestorePrevious(_root, "Cartao"));
        Assert.Equal(MemoryCardProblem.NoPrevious, e.Problem);
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
    }

    [Theory]
    [InlineData(nameof(StoreStep.RestoreCurrentAside))]
    [InlineData(nameof(StoreStep.RestorePreviousBack))]
    public async Task Failure_in_the_middle_of_a_restore_is_finished_by_the_next_one(string step)
    {
        var failAt = Enum.Parse<StoreStep>(step);
        var old = await PutCard();
        await Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None);
        var imported = await File.ReadAllBytesAsync(Bin);

        Assert.ThrowsAny<Exception>(() => Store(step => { if (step == failAt) throw new IOException("falha forçada"); }).RestorePrevious(_root, "Cartao"));

        // Nothing writes this card until the swap is finished (it would leave three files and no way back).
        if (File.Exists(Bin))
            Assert.Equal(MemoryCardProblem.SwapPending, (await Assert.ThrowsAsync<MemoryCardException>(() =>
                Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave("OUTRO"), false, CancellationToken.None))).Problem);

        Assert.Equal(["Cartao"], Stuck());
        Store().RestorePrevious(_root, "Cartao");

        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(imported, await File.ReadAllBytesAsync(Previous));
        Assert.Equal(["Cartao.bin", "Cartao.bin.anterior"], VmcFiles());
        Assert.Empty(Stuck());
    }

    [Fact]
    public async Task Leftovers_and_card_list_ignore_the_previous_file()
    {
        await PutCard();
        await Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None);
        File.Copy(Previous, Swap);

        Assert.Equal(["Cartao"], new VmcStore(_ => 1).List(_root).Select(c => c.Name));
        Assert.DoesNotContain(StickLeftovers.Find(_root, []), l => l.Path.EndsWith(".anterior") || l.Path.EndsWith(".troca"));
    }

    [Fact]
    public async Task Import_refuses_unknown_and_too_big_save_files_before_reading()
    {
        var old = await PutCard();
        var random = Path.Combine(_pc, "x.psu");
        await File.WriteAllBytesAsync(random, CardBuilder.Data(4096, 3));
        var big = Path.Combine(_pc, "big.psu");
        using (var fs = File.Create(big)) fs.SetLength(65L * 1024 * 1024);

        Assert.Equal(MemoryCardProblem.SaveFileUnknown, (await Assert.ThrowsAsync<MemoryCardException>(() =>
            Store().ImportAsync(_root, "Cartao", Fingerprint(), random, false, CancellationToken.None))).Problem);
        Assert.Equal(MemoryCardProblem.SaveFileDamaged, Assert.Throws<MemoryCardException>(() => Store().Inspect(big)).Problem);
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public async Task Import_into_a_card_with_a_damaged_save_writes_nothing()
    {
        var b = CardBuilder.From(await PutCard());
        b.SetFat(b.FileCluster("BASLUS-20312GAME1", "dados"), 0x7FFFFFFF);
        await File.WriteAllBytesAsync(Bin, b.Bytes);

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.HasDamagedSaves, e.Problem);
        Assert.Equal(["Cartao.bin"], VmcFiles());
    }

    [Fact]
    public void Inspect_reads_the_save_without_writing()
    {
        var path = PutSave("BESLES-50000NOVO", 4000);

        var incoming = Store().Inspect(path);

        Assert.Equal("BESLES-50000NOVO", incoming.Folder);
        Assert.Equal("Novo", incoming.Title);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "VMC")));
    }

    // ---- every state the four names can be left in ----

    /// <summary>
    /// Each combination of .bin (B), .bin.anterior (A), .bin.troca (T) and .bin.part (P), with different contents. What the
    /// window offers (the kind) and then "Voltar ao cartão anterior" must end with a .bin, no .troca, nothing more to
    /// recover, and every card that was in B, A or T still in some file. The .part is never a card (an unchecked write).
    /// </summary>
    [Theory]
    [InlineData("", null)]
    [InlineData("P", null)]
    [InlineData("B", null)]
    [InlineData("BP", null)]
    [InlineData("A", "Missing")]
    [InlineData("AP", "Missing")]
    [InlineData("T", "Missing")]
    [InlineData("TP", "Missing")]
    [InlineData("AT", "Missing")]
    [InlineData("ATP", "Missing")]
    [InlineData("BA", null)]
    [InlineData("BAP", null)]
    [InlineData("BT", "SwapUnfinished")]
    [InlineData("BTP", "SwapUnfinished")]
    [InlineData("BAT", "ExtraCopy")]
    [InlineData("BATP", "ExtraCopy")]
    public void Every_state_has_a_way_out_that_deletes_no_card(string files, string? kind)
    {
        var made = new Dictionary<string, string>();
        foreach (var (letter, path) in new[] { ('B', Bin), ('A', Previous), ('T', Swap), ('P', Part) })
            if (files.Contains(letter))
            {
                File.WriteAllText(path, "conteúdo " + letter);
                if (letter != 'P') made[path] = "conteúdo " + letter;
            }

        var stuck = Store().CardsToRecover(_root);
        if (kind is null) Assert.Empty(stuck);
        else Assert.Equal(Enum.Parse<McStuckKind>(kind), Assert.Single(stuck).Kind);

        string? extra = null;
        if (kind is not null) extra = Store().RestorePrevious(_root, "Cartao");
        else if (files.Contains('B') && files.Contains('A')) Store().RestorePrevious(_root, "Cartao");

        var left = Directory.GetFiles(Path.Combine(_root, "VMC")).Where(f => !f.EndsWith(".part")).Select(File.ReadAllText).ToList();
        foreach (var content in made.Values) Assert.Contains(content, left);
        Assert.False(File.Exists(Swap));
        Assert.Empty(Stuck());
        if (made.Count > 0) Assert.True(File.Exists(Bin));
        if (kind == "ExtraCopy")
        {
            Assert.Equal("Cartao_salvo", extra);
            Assert.Equal("conteúdo T", File.ReadAllText(Path.Combine(_root, "VMC", "Cartao_salvo.bin")));
        }
        else Assert.Null(extra);
    }

    [Fact]
    public void Extra_copy_takes_a_free_name_of_at_most_31_letters()
    {
        var name = new string('X', 31);
        var dir = Path.Combine(_root, "VMC");
        foreach (var suffix in new[] { ".bin", ".bin.anterior", ".bin.troca" }) File.WriteAllText(Path.Combine(dir, name + suffix), suffix);
        var first = name[..25] + "_salvo";
        File.WriteAllText(Path.Combine(dir, first + ".bin"), "outro");

        var stuck = Assert.Single(Store().CardsToRecover(_root));
        Assert.Equal(name[..24] + "_salvo2", stuck.ExtraName);
        Assert.Equal(stuck.ExtraName, Store().RestorePrevious(_root, name));
        Assert.Null(VmcStore.NameProblem(stuck.ExtraName!));
    }

    [Fact]
    public async Task Import_is_refused_while_a_swap_is_left()
    {
        var old = await PutCard();
        await File.WriteAllTextAsync(Swap, "troca parada");

        var e = await Assert.ThrowsAsync<MemoryCardException>(() => Store().ImportAsync(_root, "Cartao", Fingerprint(), PutSave(), false, CancellationToken.None));

        Assert.Equal(MemoryCardProblem.SwapPending, e.Problem);
        Assert.Equal(old, await File.ReadAllBytesAsync(Bin));
        Assert.Equal(["Cartao.bin", "Cartao.bin.troca"], VmcFiles());
    }
}
