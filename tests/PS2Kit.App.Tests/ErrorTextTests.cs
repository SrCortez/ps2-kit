using System.Net.Http;
using PS2Kit.App.Errors;
using PS2Kit.Core.Client;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;
using PS2Kit.Core.Zso;

namespace PS2Kit.App.Tests;

public sealed class ErrorTextTests
{
    private const string What = "Não consegui copiar o jogo.";

    private static IOException Io(uint hresult) => new("x", unchecked((int)hresult));

    [Theory]
    [InlineData(0x80070070u)]
    [InlineData(0x80070027u)]
    public void Disk_full(uint hresult)
    {
        var info = ErrorText.For(Io(hresult), What);
        Assert.Equal(What, info.What);
        Assert.Equal("O pendrive ficou sem espaço. Libere espaço e tente de novo.", info.Do);
    }

    [Theory]
    [InlineData(0x80070020u)]
    [InlineData(0x80070021u)]
    public void File_in_use(uint hresult) =>
        Assert.Equal("Feche o programa que está usando o arquivo e tente de novo.", ErrorText.For(Io(hresult), What).Do);

    [Theory]
    [InlineData(0x80070015u)]
    [InlineData(0x8007001Fu)]
    [InlineData(0x80070079u)]
    [InlineData(0x800701B1u)]
    public void Stick_gone(uint hresult) =>
        Assert.Equal("Confira se o pendrive está conectado e tente de novo.", ErrorText.For(Io(hresult), What).Do);

    [Fact]
    public void Drive_not_found_is_stick_gone() =>
        Assert.Equal("Confira se o pendrive está conectado e tente de novo.", ErrorText.For(new DriveNotFoundException("E:"), What).Do);

    [Fact]
    public void No_permission() =>
        Assert.Equal("O Windows não deixou mexer neste arquivo. Confira se o pendrive não está protegido contra gravação.",
            ErrorText.For(new UnauthorizedAccessException("x"), What).Do);

    [Fact]
    public void Path_too_long() =>
        Assert.False(string.IsNullOrWhiteSpace(ErrorText.For(new PathTooLongException("x"), What).Do));

    [Fact]
    public void Internet_failures()
    {
        const string expected = "Confira a internet e tente de novo.";
        Assert.Equal(expected, ErrorText.For(new HttpRequestException("x"), What).Do);
        Assert.Equal(expected, ErrorText.For(new TaskCanceledException("x"), What).Do);
    }

    [Fact]
    public void User_cancellation_is_not_an_internet_failure()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.NotEqual("Confira a internet e tente de novo.", ErrorText.For(new TaskCanceledException("x", null, cts.Token), What).Do);
    }

    [Fact]
    public void Our_own_exception_types_keep_their_message_as_the_do_part()
    {
        foreach (var e in new Exception[]
                 {
                     new StickEditException("Escolha um jogo."), new ZsoTooLargeException(), new DiscReadException("D:", null),
                     new InvalidZsoException("ZSO ruim."), new PS2Kit.Core.Cso.InvalidCsoException(),
                     PS2Kit.Core.Packages.PackageException.Of(PS2Kit.Core.Packages.PackageProblem.Damaged),
                     new PS2Kit.Core.Redump.RedumpListException(PS2Kit.Core.Redump.RedumpListException.NotAListText),
                     new PS2Kit.Core.Copy.SourceChangedException(),
                 })
            Assert.Equal(e.Message, ErrorText.For(e, What).Do);
    }

    [Fact]
    public void Core_thrown_InvalidOperationException_keeps_its_portuguese_text()
    {
        var e = Assert.Throws<InvalidOperationException>(() => PS2Kit.Core.Apps.AppRecipeSet.LoadDefault().Get("nao-existe"));
        Assert.Equal(e.Message, ErrorText.For(e, What).Do);
    }

    [Fact]
    public void Framework_thrown_exceptions_with_english_messages_stay_in_the_details()
    {
        var e = Assert.Throws<InvalidOperationException>(() => new List<int>().First());
        var info = ErrorText.For(e, What);
        Assert.Equal(Strings.Error_DoUnknown, info.Do);
        Assert.Contains(e.Message, info.Details);
    }

    [Fact]
    public void Unknown_exception_gets_the_generic_advice_and_details()
    {
        var e = new FormatException("boom");
        var info = ErrorText.For(e, What);
        Assert.Equal(Strings.Error_DoUnknown, info.Do);
        Assert.Equal("", info.Safe);
        Assert.Contains("System.FormatException", info.Details);
        Assert.Contains("boom", info.Details);
    }

    [Fact]
    public void Details_hold_the_stack_when_thrown()
    {
        Exception caught;
        try { throw new FormatException("boom"); } catch (Exception e) { caught = e; }
        Assert.Contains(nameof(Details_hold_the_stack_when_thrown), ErrorText.For(caught, What).Details);
    }

    [Fact]
    public void From_disk_failure_copies_the_four_fields()
    {
        var info = ErrorInfo.From(new DiskFailure("a", "b", "c", "d"));
        Assert.Equal(("a", "b", "c", "d"), (info.What, info.Safe, info.Do, info.Details));
    }
}
