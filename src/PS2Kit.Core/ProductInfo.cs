namespace PS2Kit.Core;

/// <summary>Identificação do produto, usada na tela "Sobre" e no cache.</summary>
public static class ProductInfo
{
    public const string Name = "PS2 Kit";

    /// <summary>Onde está o código-fonte (a licença GPL pede que ele seja oferecido junto do programa).</summary>
    public const string SourceUrl = "https://github.com/SrCortez/ps2-kit";

    /// <summary>Onde avisar de um erro.</summary>
    public const string IssuesUrl = SourceUrl + "/issues";

    /// <summary>A lista de versões publicadas, como o GitHub a entrega a programas (inclui as marcadas "de testes").</summary>
    public const string ReleasesApiUrl = "https://api.github.com/repos/SrCortez/ps2-kit/releases?per_page=20";

    /// <summary>A página de uma versão publicada.</summary>
    public static string ReleasePageUrl(Version version) => $"{SourceUrl}/releases/tag/v{version.ToString(3)}";

    /// <summary>O endereço como a pessoa lê e digita, sem o "https://".</summary>
    public static string Shown(string url) => url.StartsWith("https://", StringComparison.Ordinal) ? url["https://".Length..] : url;
}
