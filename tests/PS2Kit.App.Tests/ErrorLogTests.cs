using System.Text;
using PS2Kit.App.Errors;

namespace PS2Kit.App.Tests;

public sealed class ErrorLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-errlog-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static readonly ErrorInfo Info = new("O que houve", "A salvo", "Fazer", "Detalhes");

    [Fact]
    public void Writes_an_entry_with_the_four_parts_and_the_exception()
    {
        var log = new ErrorLog(_dir);
        log.Write(Info, new InvalidOperationException("boom"));
        var bytes = File.ReadAllBytes(Path.Combine(_dir, "erros.log"));
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.All(["O que houve", "A salvo", "Fazer", "Detalhes", "System.InvalidOperationException", "boom", "----"], t => Assert.Contains(t, text));
        Assert.Matches(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}", text);
    }

    [Fact]
    public void Appends_entries()
    {
        var log = new ErrorLog(_dir);
        log.Write(Info, null);
        log.Write(Info with { What = "segundo" }, null);
        var text = File.ReadAllText(Path.Combine(_dir, "erros.log"));
        Assert.Contains("O que houve", text);
        Assert.Contains("segundo", text);
    }

    [Fact]
    public void Rotates_above_one_megabyte()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "erros.log"), new byte[1_048_577]);
        new ErrorLog(_dir).Write(Info, null);
        Assert.Equal(1_048_577, new FileInfo(Path.Combine(_dir, "erros.1.log")).Length);
        Assert.True(new FileInfo(Path.Combine(_dir, "erros.log")).Length < 10_000);
    }

    [Fact]
    public void Never_throws_when_the_folder_cannot_be_used()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "folder");
        File.WriteAllText(blocker, "a file with the folder's name");
        Assert.Null(Record.Exception(() => new ErrorLog(blocker).Write(Info, new Exception("x"))));
    }

    [Fact]
    public void Default_is_the_folder_the_tests_set_and_never_the_real_one() =>
        Assert.Equal(PS2Kit.App.Tests.Fakes.TestErrorLog.Folder, ErrorLog.Default.Folder);

    [Fact]
    public void Unexpected_error_reaches_the_window_and_the_record()
    {
        var dialogs = new PS2Kit.App.Tests.Fakes.FakeDialogs();
        App.Report(new FormatException("boom"), () => dialogs, () => new ErrorLog(_dir));
        var shown = Assert.Single(dialogs.Errors);
        Assert.Contains("boom", shown.Details);
        Assert.Contains("boom", File.ReadAllText(Path.Combine(_dir, "erros.log")));
    }

    [Fact]
    public void Report_never_throws_even_when_the_log_or_the_window_cannot_be_built()
    {
        var dialogs = new PS2Kit.App.Tests.Fakes.FakeDialogs();
        string? last = null;
        Assert.Null(Record.Exception(() => App.Report(new Exception("x"), () => dialogs, () => throw new IOException("log"))));
        Assert.Single(dialogs.Errors); // the window still opens when only the record fails
        Assert.Null(Record.Exception(() => App.Report(new Exception("x"), () => throw new InvalidOperationException("window"), () => new ErrorLog(_dir), lastResort: t => last = t)));
        Assert.NotNull(last);
    }

    [Fact]
    public void The_stack_is_written_once()
    {
        Exception caught;
        try { throw new FormatException("boom"); } catch (Exception e) { caught = e; }
        new ErrorLog(_dir).Write(ErrorText.For(caught, "x"), caught);
        var text = File.ReadAllText(Path.Combine(_dir, "erros.log"));
        Assert.Equal(1, text.Split(nameof(The_stack_is_written_once)).Length - 1);
    }

    // E-14: a failure outside the screen thread ends the program; the user is told in one plain sentence, after the record.
    [Fact]
    public void A_fatal_error_is_recorded_and_told_and_never_throws()
    {
        string? told = null;
        App.ReportFatal(new InvalidOperationException("marca-erro-fatal"), t => told = t);
        Assert.Equal(Strings.Error_Fatal, told);
        Assert.Contains("marca-erro-fatal", PS2Kit.App.Tests.Fakes.TestErrorLog.Read());

        Assert.Null(Record.Exception(() => App.ReportFatal(new Exception("x"), _ => throw new InvalidOperationException("sem tela"))));
    }

    // E-06: the cause is often the inner exception (network, a screen's XAML, a type initializer).
    [Fact]
    public void The_details_and_the_record_carry_the_inner_exception_once()
    {
        Exception caught;
        try
        {
            try { throw new FormatException("causa de dentro"); }
            catch (Exception inner) { throw new InvalidOperationException("erro de fora", inner); }
        }
        catch (Exception e) { caught = e; }

        var info = ErrorText.For(caught, "x");
        Assert.Contains("erro de fora", info.Details);
        Assert.Contains("System.FormatException", info.Details);
        Assert.Contains("causa de dentro", info.Details);

        new ErrorLog(_dir).Write(info, caught);
        var text = File.ReadAllText(Path.Combine(_dir, "erros.log"));
        Assert.Equal(1, text.Split("causa de dentro").Length - 1);
        Assert.Equal(1, text.Split("erro de fora").Length - 1);
    }

    [Fact]
    public void An_exception_that_is_not_in_the_details_is_written_whole()
    {
        var error = new InvalidOperationException("erro de fora", new FormatException("causa de dentro"));
        new ErrorLog(_dir).Write(Info, error);
        var text = File.ReadAllText(Path.Combine(_dir, "erros.log"));
        Assert.Contains("erro de fora", text);
        Assert.Contains("causa de dentro", text);
    }
}
