using System.Text.RegularExpressions;
using PS2Kit.App.Errors;
using PS2Kit.App.Tests.Fakes;

namespace PS2Kit.App.Tests;

/// <summary>
/// The text of an exception (English, or in the language of Windows, technical) never reaches the screen by itself: only
/// <see cref="ErrorText"/> turns it into something the user can read, and the rest stays in the details.
/// </summary>
public sealed partial class NoRawExceptionTextTests
{
    /// <summary>
    /// Every place of the program that reads a <c>.Message</c>, with why it may. Any variable name counts (not only "e" and "ex")
    /// and every folder (not only ViewModels): a new one that is not here fails the test, and has to be either sent through
    /// <see cref="ErrorText"/>/<see cref="ErrorReporter"/> or listed with its reason.
    /// </summary>
    private static readonly (string File, string LineHas, string Why)[] Allowed =
    [
        // The translator itself: a message of our own code (Portuguese, says what to do) is the text; anything else goes to the details.
        ("Errors/ErrorText.cs", "!string.IsNullOrWhiteSpace(e.Message) && ThrownByOurCode(e)", "decides whether the message is ours"),
        ("Errors/ErrorText.cs", "if (HasOwnText(e)) return e.Message;", "a message of our own code"),
        // Technical text for the details of the error window and for discos.log, never the sentence the user reads.
        ("Elevation/FormatClient.cs", "private static string Technical(Exception e)", "details only"),
        ("Elevation/FormatWorker.cs", "erro inesperado no processo elevado", "discos.log only"),
        ("Elevation/FormatWorker.cs", "{ Untouched = true }), ExitNotFormatted);", "details of a DiskFailure"),
        ("Elevation/FormatWorker.cs", "details = $\"{name}: {e.GetType().Name}", "details of a DiskFailure"),
        // Not an exception: the message of the pipe protocol between the program and its elevated copy.
        ("Elevation/PipeMessages.cs", "envelope.Message", "a pipe message, not an exception"),
        // Ps1Title.Check answers in Portuguese with what to do, and Ps1Title.Write throws it as ArgumentException.
        ("Services/GamesBackend.cs", "catch (ArgumentException e) { throw new StickEditException(e.Message); }", "the text of Ps1Title.Check"),
        // Not exceptions: the texts of a job outcome and of an item that failed, written in Portuguese by the Core.
        ("ViewModels/ClientViewModel.cs", "JobOutcome.WaitingForFormat waiting => waiting.Message", "the text of a job outcome"),
        ("ViewModels/ClientViewModel.cs", "JobOutcome.Stopped stopped => stopped.Message", "the text of a job outcome"),
        ("ViewModels/ClientViewModel.cs", "{f.Name}: {f.Message}", "ItemFailure of BackupRegistry: texts of ours"),
        // Formatting code kept untouched by rule: its messages are written for the user or go to the details.
        ("ViewModels/FormatViewModel.cs", "", "formatting, by rule of the project"),
    ];

    [GeneratedRegex(@"\b\w+\.Message\b")]
    private static partial Regex RawMessage();

    private static string AppFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "PS2Kit.App");
    }

    private static IEnumerable<(string File, int Line, string Text)> MessageReads()
    {
        var root = AppFolder();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("obj/", StringComparison.Ordinal) || relative.StartsWith("bin/", StringComparison.Ordinal)) continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var code = lines[i].TrimStart().StartsWith("///", StringComparison.Ordinal) ? "" : lines[i].Split("//")[0];
                if (RawMessage().IsMatch(code)) yield return (relative, i + 1, lines[i].Trim());
            }
        }
    }

    [Fact]
    public void No_code_of_the_program_reads_an_exception_message_outside_the_listed_places()
    {
        var offenders = MessageReads()
            .Where(hit => !Allowed.Any(a => a.File == hit.File && hit.Text.Contains(a.LineHas, StringComparison.Ordinal)))
            .Select(hit => $"{hit.File}:{hit.Line}: {hit.Text}")
            .ToList();
        Assert.True(offenders.Count == 0, "Texto cru de exceção (ou .Message sem motivo registrado):" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void The_list_of_allowed_places_has_no_entry_left_over()
    {
        var reads = MessageReads().ToList();
        var stale = Allowed.Where(a => !reads.Any(hit => a.File == hit.File && hit.Text.Contains(a.LineHas, StringComparison.Ordinal)))
            .Select(a => $"{a.File}: {a.LineHas}").ToList();
        Assert.True(stale.Count == 0, "Entradas da lista que não existem mais no código:" + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    [Fact]
    public void The_scan_sees_any_variable_name_and_every_folder()
    {
        Assert.Matches(RawMessage(), "text = falha.Message;");
        Assert.Matches(RawMessage(), "x.Message");
        Assert.Contains(MessageReads(), hit => hit.File.StartsWith("Errors/", StringComparison.Ordinal));
        Assert.Contains(MessageReads(), hit => hit.File.StartsWith("Elevation/", StringComparison.Ordinal));
        Assert.Contains(MessageReads(), hit => hit.File.StartsWith("Services/", StringComparison.Ordinal));
    }

    private static IOException DiskFull() => new("There is not enough space on the disk.", unchecked((int)0x80070070));

    [Fact]
    public void Record_writes_the_log_and_returns_the_translated_four_parts()
    {
        var info = ErrorReporter.Record(DiskFull(), "O que houve aqui.");

        Assert.Equal("O que houve aqui.", info.What);
        Assert.Equal(Strings.Error_DoDiskFull, info.Do);
        Assert.Contains("There is not enough space", info.Details);
        Assert.Contains("O que houve aqui.", TestErrorLog.Read());
    }

    [Fact]
    public void Banner_adds_what_to_do_but_never_the_raw_text()
    {
        var text = ErrorReporter.Banner(DiskFull(), "Não consegui.");

        Assert.Equal("Não consegui. " + Strings.Error_DoDiskFull, text);
        Assert.DoesNotContain("There is not enough space", text);
    }

    [Fact]
    public void Banner_keeps_only_the_screens_text_when_nothing_specific_is_known()
    {
        Assert.Equal("Não consegui.", ErrorReporter.Banner(new InvalidOperationException("boom"), "Não consegui."));
    }

    [Fact]
    public void Banner_does_not_say_the_same_advice_twice()
    {
        var text = ErrorReporter.Banner(new System.Net.Http.HttpRequestException("offline"), Strings.Fill_Failed);
        Assert.Equal(Strings.Fill_Failed, text);
    }

    [Fact]
    public void Line_for_a_row_has_the_what_and_the_do_and_keeps_the_four_parts()
    {
        var (text, info) = ErrorReporter.Line(DiskFull(), Strings.Games_CopyFailed);

        Assert.Equal($"{Strings.Games_CopyFailed} {Strings.Error_DoDiskFull}", text);
        Assert.Equal(Strings.Error_DoDiskFull, info.Do);
        Assert.Contains("IOException", info.Details);
    }
}
