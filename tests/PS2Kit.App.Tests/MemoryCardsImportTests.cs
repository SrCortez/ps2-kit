using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.Tests;

/// <summary>
/// "Importar save…" and "Voltar ao cartão anterior": they write a card on the stick, so they only exist where
/// <see cref="PendingFeatures.MemoryCardWrites"/> is on. Everything is a fake: no stick, no file.
/// </summary>
public sealed class MemoryCardsImportTests
{
    private const string Root = @"X:\";
    private const string SaveFile = @"C:\saves\novo.psu";
    private static readonly PendingFeatures On = new(MemoryCardWrites: true);
    private static readonly PendingFeatures Off = new(MemoryCardWrites: false);
    private readonly FakeMemoryCardBackend _cards = new();
    private readonly FakeDialogs _dialogs = new();

    private async Task<MemoryCardsViewModel> Opened(PendingFeatures pending)
    {
        var w = new MemoryCardsViewModel(Root, _cards, _dialogs, pending);
        await w.LoadAsync();
        return w;
    }

    private void OneCard(DateTimeOffset? previous = null)
    {
        _cards.Add("Cartao", FakeMemoryCardBackend.Save("BASLUS-20312VELHO"));
        if (previous is not null) _cards.Contents["Cartao"] = _cards.Contents["Cartao"] with { PreviousDate = previous };
        _cards.Incoming[SaveFile] = new McIncoming("BESLES-50000NOVO", "Jogo Novo", null);
    }

    [Fact]
    public async Task Import_asks_then_writes_then_reads_the_card_again()
    {
        OneCard();
        var w = await Opened(On);
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(true);
        var opensBefore = _cards.Opened.Count;

        await w.ImportCommand.ExecuteAsync(null);

        Assert.Equal((Strings.Mc_ImportTitle, Strings.Mc_ImportFilter), Assert.Single(_dialogs.FilePicks));
        Assert.Equal(string.Format(Strings.Mc_ImportConfirm, "Jogo Novo", "Cartao"), Assert.Single(_dialogs.Questions));
        Assert.Equal((Root, "Cartao", "hash-Cartao", SaveFile, false), Assert.Single(_cards.Imports));
        Assert.Equal(opensBefore + 1, _cards.Opened.Count);
        Assert.Equal(Strings.Mc_Imported, w.Message);
        Assert.False(w.MessageIsError);
        Assert.True(w.ChangedStick);
    }

    [Fact]
    public async Task Answering_no_writes_nothing()
    {
        OneCard();
        var w = await Opened(On);
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(false);

        await w.ImportCommand.ExecuteAsync(null);

        Assert.Empty(_cards.Imports);
        Assert.False(w.ChangedStick);
    }

    [Fact]
    public async Task Cancelled_file_choice_writes_nothing_and_asks_nothing()
    {
        OneCard();
        var w = await Opened(On);

        await w.ImportCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_cards.Imports);
    }

    [Fact]
    public async Task Existing_save_asks_to_replace_and_yes_passes_replace()
    {
        OneCard();
        _cards.Incoming[SaveFile] = new McIncoming("BASLUS-20312VELHO", "Jogo Velho", null);
        var w = await Opened(On);
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(true);

        await w.ImportCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.Questions);   // only the replace question, not both
        Assert.Equal(string.Format(Strings.Mc_ReplaceConfirm, "Jogo Velho", "Cartao", w.Saves[0].DateText), question);
        Assert.True(Assert.Single(_cards.Imports).Replace);
    }

    [Fact]
    public async Task Save_file_that_does_not_read_says_why_and_asks_nothing()
    {
        OneCard();
        _cards.InspectError = new MemoryCardException(MemoryCardProblem.SaveFileUnknown, "x");
        var w = await Opened(On);
        _dialogs.Files.Enqueue(SaveFile);

        await w.ImportCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_cards.Imports);
        Assert.Equal(Strings.Mc_ErrSaveFileUnknown, w.Message);
        Assert.True(w.MessageIsError);
    }

    [Fact]
    public async Task Card_full_says_how_much_is_needed()
    {
        OneCard();
        _cards.ImportError = new MemoryCardException(MemoryCardProblem.CardFull, "x", 1200, 300);
        var w = await Opened(On);
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(true);

        await w.ImportCommand.ExecuteAsync(null);

        Assert.Equal(string.Format(Strings.Mc_ErrCardFull, "1.200", "300"), w.Message);
        Assert.True(w.MessageIsError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Damaged_or_interrupted_card_turns_import_off_with_the_reason(bool interrupted)
    {
        _cards.Add("Cartao", canWrite: false, FakeMemoryCardBackend.Save("BASLUS-20312VELHO"));
        _cards.Contents["Cartao"] = _cards.Contents["Cartao"] with { Interrupted = interrupted };
        var w = await Opened(On);

        Assert.False(w.ImportCommand.CanExecute(null));
        Assert.Equal(interrupted ? Strings.Mc_ErrInterruptedWrite : Strings.Mc_ErrHasDamagedSaves, w.ImportDisabledReason);
    }

    [Fact]
    public async Task Window_cannot_close_while_writing()
    {
        OneCard();
        var w = await Opened(On);
        var gate = new TaskCompletionSource();
        _cards.ImportGate = gate.Task;
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(true);

        var running = w.ImportCommand.ExecuteAsync(null);

        Assert.True(w.IsBusy);
        Assert.Equal(Strings.Mc_Importing, w.BusyText);
        Assert.False(w.ImportCommand.CanExecute(null));
        Assert.False(w.ExportCommand.CanExecute(null));
        Assert.False(w.RestorePreviousCommand.CanExecute(null));
        gate.SetResult();
        await running;
        Assert.False(w.IsBusy);
    }

    [Fact]
    public async Task Drive_gone_shows_the_stick_text()
    {
        OneCard();
        _cards.ImportError = new StickEditException(StickGameEdits.StickMissingText);
        var w = await Opened(On);
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(true);

        await w.ImportCommand.ExecuteAsync(null);

        Assert.Equal(StickGameEdits.StickMissingText, w.Message);
        Assert.True(w.MessageIsError);
    }

    [Fact]
    public async Task Previous_is_offered_only_when_it_exists_and_asks_first()
    {
        OneCard();
        var none = await Opened(On);
        Assert.False(none.RestorePreviousCommand.CanExecute(null));
        Assert.Equal(Strings.Mc_NoPreviousReason, none.PreviousDisabledReason);

        var when = new DateTimeOffset(2026, 12, 16, 20, 30, 0, TimeSpan.Zero);
        OneCard(previous: when);
        var w = await Opened(On);
        Assert.True(w.RestorePreviousCommand.CanExecute(null));
        Assert.Null(w.PreviousDisabledReason);

        _dialogs.Answers.Enqueue(false);
        await w.RestorePreviousCommand.ExecuteAsync(null);
        Assert.Empty(_cards.Restores);
        Assert.Equal(string.Format(Strings.Mc_PreviousConfirm, "Cartao", when.ToLocalTime().ToString("g", Format.Culture)), _dialogs.Questions[^1]);

        _dialogs.Answers.Enqueue(true);
        await w.RestorePreviousCommand.ExecuteAsync(null);
        Assert.Equal((Root, "Cartao"), Assert.Single(_cards.Restores));
        Assert.Equal(Strings.Mc_PreviousDone, w.Message);
        Assert.True(w.ChangedStick);
    }

    [Fact]
    public async Task Missing_card_with_a_previous_one_shows_the_recover_text()
    {
        _cards.Recover.Add(new McStuck("Perdido", McStuckKind.Missing, null));
        var w = await Opened(On);

        Assert.Equal(string.Format(Strings.Mc_Recover, "Perdido"), w.RecoverText);
        Assert.True(w.RestorePreviousCommand.CanExecute(null));
        _dialogs.Answers.Enqueue(true);
        await w.RestorePreviousCommand.ExecuteAsync(null);
        Assert.Equal((Root, "Perdido"), Assert.Single(_cards.Restores));
    }

    [Fact]
    public async Task In_the_release_build_nothing_reaches_the_writes()
    {
        OneCard(previous: DateTimeOffset.UtcNow);
        _cards.Recover.Add(new McStuck("Perdido", McStuckKind.Missing, null));
        var w = await Opened(Off);
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(true);
        _dialogs.Answers.Enqueue(true);

        Assert.False(w.ShowWrites);
        Assert.False(w.ImportCommand.CanExecute(null));
        Assert.False(w.RestorePreviousCommand.CanExecute(null));
        Assert.Null(w.RecoverText);
        // Even run by force, the commands do nothing.
        await w.ImportCommand.ExecuteAsync(null);
        await w.RestorePreviousCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.FilePicks);
        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_cards.Imports);
        Assert.Empty(_cards.Restores);
        // Listing and exporting stay.
        Assert.Single(w.Saves);
        w.SelectedSave = w.Saves[0];
        Assert.True(w.ExportCommand.CanExecute(null));
    }

    [Fact]
    public void The_switch_is_on_in_debug_and_off_in_release()
    {
#if DEBUG
        Assert.True(PendingFeatures.Current.MemoryCardWrites);
#else
        Assert.False(PendingFeatures.Current.MemoryCardWrites);
#endif
    }

    [Fact]
    public async Task Swap_left_half_way_on_a_listed_card_does_not_say_it_vanished_and_turns_import_off()
    {
        OneCard();
        _cards.Recover.Add(new McStuck("Cartao", McStuckKind.SwapUnfinished, null));
        var w = await Opened(On);

        Assert.Equal(string.Format(Strings.Mc_RecoverSwap, "Cartao"), w.RecoverText);
        Assert.DoesNotContain("sumiu", w.RecoverText);
        Assert.False(w.ImportCommand.CanExecute(null));
        Assert.Equal(Strings.Mc_ErrSwapPending, w.ImportDisabledReason);
        Assert.True(w.RestorePreviousCommand.CanExecute(null));

        _dialogs.Answers.Enqueue(true);
        _cards.Recover.Clear();   // what the stick shows once the swap is finished
        await w.RestorePreviousCommand.ExecuteAsync(null);

        Assert.Equal(string.Format(Strings.Mc_RecoverConfirm, "Cartao"), _dialogs.Questions[^1]);
        Assert.Equal((Root, "Cartao"), Assert.Single(_cards.Restores));
        Assert.Null(w.RecoverText);
        Assert.True(w.ImportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Extra_copy_becomes_a_card_and_the_window_says_its_name()
    {
        OneCard(previous: DateTimeOffset.UtcNow);
        _cards.Recover.Add(new McStuck("Cartao", McStuckKind.ExtraCopy, "Cartao_salvo"));
        _cards.RestoreResult = "Cartao_salvo";
        var w = await Opened(On);

        Assert.Equal(string.Format(Strings.Mc_RecoverExtra, "Cartao", "Cartao_salvo"), w.RecoverText);
        Assert.DoesNotContain("sumiu", w.RecoverText);
        Assert.False(w.ImportCommand.CanExecute(null));

        _dialogs.Answers.Enqueue(true);
        _cards.Recover.Clear();
        await w.RestorePreviousCommand.ExecuteAsync(null);

        Assert.Equal((Root, "Cartao"), Assert.Single(_cards.Restores));
        Assert.Equal(string.Format(Strings.Mc_RecoverExtraDone, "Cartao_salvo"), w.Message);
    }

    [Fact]
    public async Task Card_changed_while_the_save_file_is_read_asks_nothing_and_writes_nothing()
    {
        OneCard();
        _cards.Add("Outro", FakeMemoryCardBackend.Save("BASLUS-20312OUTRO"));
        var w = await Opened(On);
        var gate = new TaskCompletionSource();
        _cards.InspectGate = gate.Task;
        _dialogs.Files.Enqueue(SaveFile);
        _dialogs.Answers.Enqueue(true);

        var running = w.ImportCommand.ExecuteAsync(null);
        w.SelectedCard = w.Cards[1];
        await w.WaitIdleAsync();
        gate.SetResult();
        await running;

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_cards.Imports);
    }
}
