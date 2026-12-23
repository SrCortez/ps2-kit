using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;
using System.Net.Http;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.Tests;

/// <summary>"Memory cards…" of the Jogos tab and its window: listing and exporting. Everything is a fake: no stick, no file.</summary>
public sealed class MemoryCardsTests
{
    private const string Root = @"X:\";
    private readonly FakeMemoryCardBackend _cards = new();
    private readonly FakeDialogs _dialogs = new();

    private MemoryCardsViewModel Window(PendingFeatures? pending = null) => new(Root, _cards, _dialogs, pending);

    private async Task<GamesViewModel> Games(bool withDrive = true)
    {
        var drives = new FakeDriveService();
        var vm = new GamesViewModel(new FakeGamesBackend(), new FakeArtService(), drives, _dialogs, memoryCards: _cards);
        if (withDrive)
        {
            var target = new DriveTarget(Root, TargetFileSystem.Fat32, 1_000_000);
            drives.Targets[Root] = target;
            await vm.SetDriveAsync(target);
        }
        return vm;
    }

    [Fact]
    public async Task Button_needs_a_drive_and_says_why_it_is_off()
    {
        var off = await Games(withDrive: false);
        Assert.False(off.MemoryCardsCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_NoDrive, off.MemoryCardsDisabledReason);

        var on = await Games();
        Assert.True(on.MemoryCardsCommand.CanExecute(null));
        Assert.Equal("", on.MemoryCardsDisabledReason);
    }

    [Fact]
    public async Task Opens_the_window_and_marks_the_panel_busy_until_it_closes()
    {
        _cards.Add("A", FakeMemoryCardBackend.Save("BASLUS-20312X"));
        var vm = await Games();
        bool busyWhileOpen = false;
        _dialogs.OnMemoryCards = _ => busyWhileOpen = vm.IsPanelBusy;

        await vm.MemoryCardsCommand.ExecuteAsync(null);

        var w = Assert.Single(_dialogs.MemoryCardWindows);
        Assert.True(busyWhileOpen);
        Assert.False(vm.IsPanelBusy);
        Assert.Single(w.Saves);
    }

    [Fact]
    public async Task Shows_the_saves_of_the_first_card()
    {
        _cards.Add("A", FakeMemoryCardBackend.Save("BASLUS-20312X", sizeKb: 7412), FakeMemoryCardBackend.Save("OUTRO"));
        _cards.Add("B", FakeMemoryCardBackend.Save("BESLES-11111Y"));
        var w = Window();

        await w.LoadAsync();

        Assert.Equal(["A", "B"], w.Cards.Select(c => c.Entry.Name));
        Assert.Equal(w.Cards.Select(c => c.Text), w.Cards.Select(c => c.ToString()));   // what a screen reader says
        Assert.Equal("A", w.SelectedCard?.Entry.Name);
        Assert.Equal(["BASLUS-20312X", "OUTRO"], w.Saves.Select(s => s.Folder));
        Assert.Equal("7.412 KB", w.Saves[0].SizeText);
        Assert.Equal("Livre: 7.412 KB de 8.001 KB", w.FreeText);
        Assert.Null(w.EmptyText);
        Assert.NotEqual("—", w.Saves[0].DateText);
    }

    [Fact]
    public async Task Game_name_comes_from_the_base_then_the_title_then_the_folder()
    {
        _cards.Titles["SLUS_203.12"] = "Jogo da Base";
        _cards.Add("A",
            FakeMemoryCardBackend.Save("BASLUS-20312X", title: "Título do icon.sys"),
            FakeMemoryCardBackend.Save("BESLES-99999Y", title: "Título do icon.sys"),
            FakeMemoryCardBackend.Save("PASTA"));
        var w = Window();

        await w.LoadAsync();

        Assert.Equal(["Jogo da Base", "Título do icon.sys", "PASTA"], w.Saves.Select(s => s.Game));
        Assert.Equal("Título do icon.sys", w.Saves[0].Title);
    }

    [Fact]
    public async Task Titles_that_fail_to_load_do_not_stop_the_list()
    {
        _cards.TitlesError = new HttpRequestException("sem internet");
        _cards.Add("A", FakeMemoryCardBackend.Save("BASLUS-20312X", title: "Do cartão"));
        var w = Window();

        await w.LoadAsync();

        Assert.Equal("Do cartão", Assert.Single(w.Saves).Game);
        Assert.False(w.MessageIsError);
    }

    [Fact]
    public async Task Changing_the_card_reads_the_other_and_drops_a_late_answer()
    {
        _cards.Add("A", FakeMemoryCardBackend.Save("DO-A"));
        _cards.Add("B", FakeMemoryCardBackend.Save("DO-B"));
        var w = Window();
        await w.LoadAsync();
        var gate = new TaskCompletionSource();
        _cards.OpenGates["A"] = gate.Task;

        w.SelectedCard = w.Cards[1];
        await w.WaitIdleAsync();
        Assert.Equal(["DO-B"], w.Saves.Select(s => s.Folder));
        w.SelectedCard = w.Cards[0];         // A answers late…
        w.SelectedCard = w.Cards[1];         // …after B was chosen again
        gate.SetResult();
        await w.WaitIdleAsync();

        Assert.Equal(["DO-B"], w.Saves.Select(s => s.Folder));
    }

    [Fact]
    public async Task No_cards_and_no_saves_say_so()
    {
        var none = Window();
        await none.LoadAsync();
        Assert.Equal(Strings.Mc_NoCards, none.EmptyText);
        Assert.False(none.ExportCommand.CanExecute(null));

        _cards.Add("A");
        var empty = Window();
        await empty.LoadAsync();
        Assert.Equal(Strings.Mc_NoSaves, empty.EmptyText);
    }

    [Fact]
    public async Task Card_that_does_not_open_shows_its_error_and_no_rows()
    {
        _cards.Add("A", FakeMemoryCardBackend.Save("X"));
        _cards.OpenErrors["A"] = new MemoryCardException(MemoryCardProblem.CardDamaged, "detalhe técnico");
        var w = Window(new PendingFeatures(MemoryCardWrites: true));

        await w.LoadAsync();

        Assert.Empty(w.Saves);
        Assert.True(w.MessageIsError);
        Assert.Equal(Strings.Mc_ErrCardDamaged, w.Message);
        Assert.Equal("", w.FreeText);
        Assert.Null(w.EmptyText);
    }

    [Fact]
    public async Task Stick_gone_while_reading_says_so()
    {
        _cards.Add("A");
        _cards.OpenErrors["A"] = new StickEditException(StickGameEdits.StickMissingText);
        var w = Window();

        await w.LoadAsync();

        Assert.Equal(StickGameEdits.StickMissingText, w.Message);
        Assert.True(w.MessageIsError);
    }

    [Fact]
    public async Task Damaged_save_is_marked_and_cannot_be_exported()
    {
        _cards.Add("A", FakeMemoryCardBackend.Save("BOM"), FakeMemoryCardBackend.Save("RUIM", damaged: true), FakeMemoryCardBackend.Save("PASTAS", hasFolders: true));
        var w = Window();
        await w.LoadAsync();

        Assert.EndsWith(Strings.Mc_SaveBroken, w.Saves[1].Game);
        Assert.True(w.Saves[0].CanExport);
        Assert.False(w.Saves[1].CanExport);
        Assert.False(w.Saves[2].CanExport);
        w.SelectedSave = w.Saves[1];
        Assert.False(w.ExportCommand.CanExecute(null));
        w.SelectedSave = w.Saves[0];
        Assert.True(w.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Export_asks_where_and_reports()
    {
        _cards.Add("A", FakeMemoryCardBackend.Save("BASLUS-20312X"));
        var w = Window();
        await w.LoadAsync();
        w.SelectedSave = w.Saves[0];

        _dialogs.SaveFiles.Enqueue(null);
        await w.ExportCommand.ExecuteAsync(null);
        Assert.Empty(_cards.Exports);
        Assert.Equal((Strings.Mc_ExportTitle, "BASLUS-20312X.psu", Strings.Mc_ExportFilter), Assert.Single(_dialogs.SavePicks));

        _dialogs.SaveFiles.Enqueue(@"C:\saves\x.psu");
        await w.ExportCommand.ExecuteAsync(null);

        Assert.Equal((Root, "A", "BASLUS-20312X", @"C:\saves\x.psu"), Assert.Single(_cards.Exports));
        Assert.Equal(string.Format(Strings.Mc_Exported, @"C:\saves\x.psu"), w.Message);
        Assert.False(w.MessageIsError);
        Assert.False(w.IsBusy);
    }

    [Fact]
    public async Task Export_error_is_shown_in_the_window()
    {
        _cards.Add("A", FakeMemoryCardBackend.Save("X"));
        _cards.ExportError = new MemoryCardException(MemoryCardProblem.PcWriteFailed, "access denied at C:\\x");
        var w = Window();
        await w.LoadAsync();
        w.SelectedSave = w.Saves[0];
        _dialogs.SaveFiles.Enqueue(@"C:\x.psu");

        await w.ExportCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Mc_ErrPcWriteFailed, w.Message);
        Assert.True(w.MessageIsError);
        Assert.Empty(_dialogs.Errors);
    }
}
