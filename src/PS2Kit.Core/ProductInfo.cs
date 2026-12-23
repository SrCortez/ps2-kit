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

    /// <summary>A lista de mods e traduções com o código do jogo original (ver <see cref="Art.ModArtList"/>), no repositório do projeto.</summary>
    public const string ModArtListUrl = "https://raw.githubusercontent.com/SrCortez/ps2-kit/main/listas/artes-de-mods.json";

    /// <summary>
    /// O catálogo de traduções de Super Nintendo (etapa 15, ver <see cref="Snes.TranslationCatalog"/>). Enquanto o repositório não
    /// for aberto, o endereço responde 404 e a seção fica no modo "tradução de um arquivo", sem aviso. Nunca leva chave de acesso.
    /// </summary>
    public const string TranslationCatalogUrl = "https://raw.githubusercontent.com/SrCortez/traducoes-snes/main/catalogo.json";

    /// <summary>A página de uma versão publicada.</summary>
    public static string ReleasePageUrl(Version version) => $"{SourceUrl}/releases/tag/v{version.ToString(3)}";

    /// <summary>The site of the program.</summary>
    public const string SiteUrl = "https://ps2kit.pages.dev";

    /// <summary>
    /// Where the notice of a new version sends the person: the "Atualizar" page of the site (what changed, how to update keeping the
    /// settings, the download), and not the releases page of GitHub. The site has it in Portuguese, English and Spanish; any other
    /// language of the program goes to the English one.
    /// </summary>
    /// <param name="language">"pt", "en" or "es", as in <c>Texts.Language_Code</c>.</param>
    public static string UpdatePageUrl(string language) => SiteUrl + language switch
    {
        "pt" => "/atualizar/",
        "es" => "/es/actualizar/",
        _ => "/en/update/",
    };

    /// <summary>A página de downloads do Redump, onde a pessoa baixa a lista do PlayStation 2. O programa só abre a página.</summary>
    public const string RedumpDownloadsUrl = "https://redump.info/downloads";

    /// <summary>O endereço como a pessoa lê e digita, sem o "https://".</summary>
    public static string Shown(string url) => url.StartsWith("https://", StringComparison.Ordinal) ? url["https://".Length..] : url;
}
