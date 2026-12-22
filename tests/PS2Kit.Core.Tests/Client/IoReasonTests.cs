using System.Text.RegularExpressions;
using PS2Kit.Core.Client;
using PS2Kit.Core.Ps1;

namespace PS2Kit.Core.Tests.Client;

/// <summary>
/// B-03: the text of an exception of Windows or .NET never reaches the screen through the stick-update job. Only a
/// message this program wrote passes; anything else becomes a fixed pt-BR reason.
/// </summary>
public sealed partial class IoReasonTests
{
    private static IOException Win32(uint hresult) => new("The system cannot do that to 'G:\\DVD\\X.iso'.", unchecked((int)hresult));

    [Theory]
    [InlineData(0x80070070, "a unidade ficou sem espaço")]
    [InlineData(0x80070027, "a unidade ficou sem espaço")]
    [InlineData(0x80070020, "o arquivo está em uso por outro programa")]
    [InlineData(0x80070021, "o arquivo está em uso por outro programa")]
    [InlineData(0x80070013, "a unidade está protegida contra gravação")]
    [InlineData(0x80070015, "a unidade foi desconectada ou não está pronta")]
    [InlineData(0x8007001F, "a unidade foi desconectada ou não está pronta")]
    [InlineData(0x800701B1, "a unidade foi desconectada ou não está pronta")]
    [InlineData(0x8007045D, "a unidade deu erro ao ler ou gravar (ela pode estar com defeito)")]
    [InlineData(0x800700CE, "o caminho do arquivo é comprido demais para o Windows")]
    [InlineData(0x800700B7, "o Windows recusou a operação; tente de novo e, se repetir, veja o registro de erros nas Configurações")]
    public void Windows_error_codes_have_a_fixed_reason(uint hresult, string reason) =>
        Assert.Equal(reason, IoReason.Of(Win32(hresult)));

    [Fact]
    public void Exception_types_have_a_fixed_reason()
    {
        Assert.Equal("o Windows não deu permissão (a unidade pode estar protegida contra gravação)", IoReason.Of(new UnauthorizedAccessException("Access to the path is denied.")));
        Assert.Equal("o caminho do arquivo é comprido demais para o Windows", IoReason.Of(new PathTooLongException("too long")));
        Assert.Equal("a unidade foi desconectada ou não está pronta", IoReason.Of(new DriveNotFoundException("no drive")));
        Assert.Equal("a pasta não foi encontrada (a unidade pode ter sido desconectada)", IoReason.Of(new DirectoryNotFoundException("no dir")));
        Assert.Equal("o arquivo não foi encontrado", IoReason.Of(new FileNotFoundException("no file")));
        Assert.Equal("não consegui baixar da internet", IoReason.Of(new HttpRequestException("No such host is known.")));
        Assert.Equal(IoReason.Unknown, IoReason.Of(new InvalidOperationException("Sequence contains no elements")));
    }

    [Fact]
    public void The_unknown_reason_says_what_to_do()
    {
        Assert.Contains("tente de novo", IoReason.Unknown);
        Assert.Contains("tente de novo", IoReason.Unexpected, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_message_thrown_by_windows_is_never_ours()
    {
        var missing = Path.Combine(Path.GetTempPath(), "ps2kit-nao-existe-" + Guid.NewGuid().ToString("N"), "x.bin");
        var e = Assert.ThrowsAny<IOException>(() => File.OpenRead(missing));

        Assert.Null(IoReason.OwnText(e));
        Assert.DoesNotContain(missing, IoReason.Of(e));
    }

    [Fact]
    public void A_message_of_net_itself_is_never_ours()
    {
        var e = Assert.Throws<InvalidOperationException>(() => new List<int>().First());

        Assert.Null(IoReason.OwnText(e));
    }

    [Fact]
    public void An_exception_never_thrown_is_not_taken_for_ours() =>
        Assert.Null(IoReason.OwnText(new IOException("Texto de origem desconhecida.")));

    [Fact]
    public void A_message_thrown_by_this_program_passes()
    {
        var e = Assert.Throws<IOException>(Thrower);

        Assert.Equal("A unidade não está pronta. Confira se o pendrive está conectado e tente de novo.", IoReason.OwnText(e));

        static void Thrower() => throw new IOException("A unidade não está pronta. Confira se o pendrive está conectado e tente de novo.");
    }

    [Fact]
    public void An_exception_type_of_this_program_passes_even_before_it_is_thrown()
    {
        Assert.Equal("Não consegui baixar os arquivos de PS1.", IoReason.OwnText(new Ps1AssetException("Não consegui baixar os arquivos de PS1.")));
        Assert.Equal("falta o arquivo \"ul.x.00\"", IoReason.OwnText(new StickReadException("falta o arquivo \"ul.x.00\"")));
    }

    // ---- no file of the stick-update job builds text from an exception's message ----

    /// <summary>The one place allowed to read an exception's message: it decides whether the message is ours.</summary>
    private static readonly string[] Allowed = ["IoReason.cs"];

    [GeneratedRegex(@"\b\w+\.Message\b")]
    private static partial Regex RawMessage();

    private static string ClientFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "PS2Kit.Core", "Client");
    }

    [Fact]
    public void No_file_of_the_update_job_uses_a_raw_exception_message()
    {
        var offenders = new List<string>();
        var files = Directory.EnumerateFiles(ClientFolder(), "*.cs").ToList();
        Assert.Contains(files, f => Path.GetFileName(f) == "ClientJobRunner.cs");
        foreach (var file in files)
        {
            if (Allowed.Contains(Path.GetFileName(file))) continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var code = lines[i].Split("//")[0];
                if (RawMessage().IsMatch(code)) offenders.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(offenders.Count == 0, "Texto cru de exceção no trabalho do pendrive:" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }
}
