using PS2Kit.App.Errors;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.Tests;

/// <summary>Each refusal of the memory card code has its own sentence; the technical detail never reaches the screen.</summary>
public sealed class MemoryCardTextTests
{
    [Fact]
    public void Every_problem_has_a_text_that_is_not_empty()
    {
        foreach (var p in Enum.GetValues<MemoryCardProblem>())
        {
            var text = MemoryCardText.For(new MemoryCardException(p, "TECHNICAL DETAIL", 12, 34));
            Assert.False(string.IsNullOrWhiteSpace(text), p.ToString());
            Assert.DoesNotContain("TECHNICAL", text);
            Assert.DoesNotContain("{", text);
        }
    }

    [Fact]
    public void Card_full_and_stick_full_carry_their_numbers()
    {
        Assert.Contains("1.200 KB", MemoryCardText.For(new MemoryCardException(MemoryCardProblem.CardFull, "x", 1200, 300)));
        Assert.Contains("300 KB", MemoryCardText.For(new MemoryCardException(MemoryCardProblem.CardFull, "x", 1200, 300)));
        Assert.Contains("25 MB", MemoryCardText.For(new MemoryCardException(MemoryCardProblem.StickFull, "x", 25)));
    }

    [Fact]
    public void Without_the_writes_no_text_sends_to_a_hidden_button()
    {
        string[] hidden = [Strings.Mc_Import, Strings.Mc_Previous, Strings.Mc_Bring, "importe", "Importe"];
        foreach (var p in Enum.GetValues<MemoryCardProblem>())
        {
            var text = MemoryCardText.For(new MemoryCardException(p, "x", 1, 1), writesOn: false);
            if (p is MemoryCardProblem.SwapPending or MemoryCardProblem.SaveExists or MemoryCardProblem.NoPrevious or MemoryCardProblem.NameTakenByFile or MemoryCardProblem.CheckFailed) continue;   // only the hidden writes raise these
            foreach (var h in hidden) Assert.DoesNotContain(h.TrimEnd('…'), text);
        }
        Assert.NotEqual(Strings.Mc_ErrCardDamaged, MemoryCardText.For(new MemoryCardException(MemoryCardProblem.CardDamaged, "x"), writesOn: false));
        Assert.Equal(Strings.Mc_ErrCardDamaged, MemoryCardText.For(new MemoryCardException(MemoryCardProblem.CardDamaged, "x"), writesOn: true));
    }
}
