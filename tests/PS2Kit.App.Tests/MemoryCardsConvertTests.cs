using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.Tests;

/// <summary>
/// "Trazer do PCSX2…" (writes a new card on the stick: hidden where <see cref="PendingFeatures.MemoryCardWrites"/> is off) and
/// "Levar para o PCSX2…" (writes only on the computer: always there). Everything is a fake.
/// </summary>
public sealed class MemoryCardsConvertTests
{
    private const string Root = @"X:\";
    private static readonly PendingFeatures On = new(MemoryCardWrites: true);
    private static readonly PendingFeatures Off = new(MemoryCardWrites: false);
    private readonly FakeMemoryCardBackend _cards = new();
    private readonly FakeDialogs _dialogs = new();

    private async Task<MemoryCardsViewModel> Opened(PendingFeatures pending, bool exFat = false)
    {
        var w = new MemoryCardsViewModel(Root, _cards, _dialogs, pending, exFat);
        await w.LoadAsync();
        return w;
    }

    [Theory]
    [InlineData(@"C:\pcsx2\Mcd001.ps2", "Mcd001")]
    [InlineData(@"C:\pcsx2\Cartão do João.ps2", "Cartao do Joao")]
    [InlineData(@"C:\pcsx2\um nome muito comprido para um cartão de PS2.ps2", "um nome muito comprido para um")]
    [InlineData(@"C:\pcsx2\ação.ps2", "acao")]
    [InlineData(@"C:\pcsx2\日本.ps2", "Cartao")]
    public async Task Bring_suggests_a_clean_name_from_the_file(string file, string expected)
    {
        var w = await Opened(On);
        _dialogs.Files.Enqueue(file);

        await w.BringCommand.ExecuteAsync(null);

        Assert.Equal((Strings.Mc_BringTitle, Strings.Mc_BringFilter), Assert.Single(_dialogs.FilePicks));
        Assert.True(w.IsBringing);
        Assert.Equal(expected, w.BringName);
        Assert.Null(VmcStore.NameProblem(w.BringName));
        Assert.Empty(_cards.Brings);   // nothing written before "Gravar no pendrive"
    }

    [Fact]
    public async Task Bad_or_repeated_name_is_said_before_writing()
    {
        _cards.Add("Existe");
        var w = await Opened(On);
        _dialogs.Files.Enqueue(@"C:\pcsx2\Mcd001.ps2");
        await w.BringCommand.ExecuteAsync(null);

        w.BringName = "a/b";
        await w.ConfirmBringCommand.ExecuteAsync(null);
        Assert.Equal(VmcStore.NameProblem("a/b"), w.Message);
        Assert.True(w.MessageIsError);

        w.BringName = "existe";
        await w.ConfirmBringCommand.ExecuteAsync(null);
        Assert.Equal(VmcStore.ExistsText, w.Message);

        _cards.Recover.Add(new McStuck("Guardado", McStuckKind.Missing, null));
        await w.LoadAsync();
        w.BringName = "guardado";
        await w.ConfirmBringCommand.ExecuteAsync(null);
        Assert.Equal(VmcStore.KeptCopyText, w.Message);

        Assert.Empty(_cards.Brings);
        Assert.True(w.IsBringing);
    }

    [Fact]
    public async Task Brought_card_is_selected_and_listed()
    {
        _cards.Add("Antigo");
        var w = await Opened(On);
        _dialogs.Files.Enqueue(@"C:\pcsx2\Mcd001.ps2");
        await w.BringCommand.ExecuteAsync(null);
        _cards.OnBring = name => _cards.Add(name, FakeMemoryCardBackend.Save("BASLUS-20312DO-PCSX2"));

        await w.ConfirmBringCommand.ExecuteAsync(null);

        Assert.Equal((@"C:\pcsx2\Mcd001.ps2", Root, "Mcd001"), Assert.Single(_cards.Brings));
        Assert.False(w.IsBringing);
        Assert.Equal("Mcd001", w.SelectedCard?.Entry.Name);
        Assert.Equal("BASLUS-20312DO-PCSX2", Assert.Single(w.Saves).Folder);
        Assert.Equal(string.Format(Strings.Mc_Brought, "Mcd001"), w.Message);
        Assert.True(w.ChangedStick);
    }

    [Fact]
    public async Task Bring_refusal_from_the_card_says_why()
    {
        var w = await Opened(On);
        _dialogs.Files.Enqueue(@"C:\pcsx2\Mcd001.ps2");
        await w.BringCommand.ExecuteAsync(null);
        _cards.BringError = new MemoryCardException(MemoryCardProblem.BadChecksum, "x");

        await w.ConfirmBringCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Mc_ErrBadChecksum, w.Message);
        Assert.True(w.MessageIsError);
    }

    [Fact]
    public async Task Cancel_closes_the_name_strip_without_writing()
    {
        var w = await Opened(On);
        _dialogs.Files.Enqueue(@"C:\pcsx2\Mcd001.ps2");
        await w.BringCommand.ExecuteAsync(null);

        w.CancelBringCommand.Execute(null);

        Assert.False(w.IsBringing);
        Assert.False(w.ConfirmBringCommand.CanExecute(null));
        Assert.Empty(_cards.Brings);
    }

    [Fact]
    public async Task Bring_is_hidden_in_the_release_build()
    {
        var w = await Opened(Off);
        _dialogs.Files.Enqueue(@"C:\pcsx2\Mcd001.ps2");

        Assert.False(w.BringCommand.CanExecute(null));
        await w.BringCommand.ExecuteAsync(null);
        Assert.False(w.IsBringing);
        await w.ConfirmBringCommand.ExecuteAsync(null);
        Assert.Empty(_dialogs.FilePicks);
        Assert.Empty(_cards.Brings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Send_asks_where_and_reports(bool writesOn)
    {
        _cards.Add("Cartao", FakeMemoryCardBackend.Save("BASLUS-20312X"));
        var w = await Opened(writesOn ? On : Off);
        _dialogs.SaveFiles.Enqueue(@"C:\pcsx2\Cartao.ps2");

        Assert.True(w.SendCommand.CanExecute(null));   // writes only on the computer: there in every build
        await w.SendCommand.ExecuteAsync(null);

        Assert.Equal((Strings.Mc_SendTitle, "Cartao.ps2", Strings.Mc_SendFilter), Assert.Single(_dialogs.SavePicks));
        Assert.Equal((Root, "Cartao", @"C:\pcsx2\Cartao.ps2"), Assert.Single(_cards.Sends));
        Assert.Equal(string.Format(Strings.Mc_Sent, @"C:\pcsx2\Cartao.ps2"), w.Message);
        Assert.False(w.ChangedStick);
    }

    [Fact]
    public async Task Send_is_off_for_a_card_that_should_not_travel_and_says_why()
    {
        _cards.Add("Cartao", canWrite: false, FakeMemoryCardBackend.Save("BASLUS-20312X", damaged: true));
        var on = await Opened(On);
        Assert.False(on.SendCommand.CanExecute(null));
        Assert.Equal(Strings.Mc_ErrHasDamagedSaves, on.SendDisabledReason);

        var off = await Opened(Off);
        Assert.Equal(Strings.Mc_ErrHasDamagedSavesRead, off.SendDisabledReason);

        _cards.Contents["Cartao"] = _cards.Contents["Cartao"] with { Interrupted = true };
        Assert.Equal(Strings.Mc_ErrInterruptedWrite, (await Opened(Off)).SendDisabledReason);
    }

    [Fact]
    public async Task Damaged_card_in_the_release_build_says_something_useful()
    {
        _cards.Add("Cartao");
        _cards.OpenErrors["Cartao"] = new MemoryCardException(MemoryCardProblem.CardDamaged, "x");
        var w = await Opened(Off);
        Assert.Equal(Strings.Mc_ErrCardDamagedRead, w.Message);
    }

    [Fact]
    public async Task Exfat_drive_shows_the_note()
    {
        Assert.Null((await Opened(On)).ExFatNote);
        Assert.Equal(VmcStore.ExFatText, (await Opened(On, exFat: true)).ExFatNote);
    }
}
