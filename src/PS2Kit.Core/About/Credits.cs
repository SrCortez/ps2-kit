using System.Text.RegularExpressions;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Art;
using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;
using PS2Kit.Core.Themes;

namespace PS2Kit.Core.About;

/// <summary>One line of the credits: what we use, who owns it, where it lives and under which license.</summary>
public sealed record CreditLine(string What, string Owner, string Address, string License);

/// <summary>
/// Credits for the "About" screen. The downloaded part is built from the same source lists the program uses
/// (apps, art, PS1 files, title list), so a new source cannot be added without showing up here.
/// </summary>
public static partial class Credits
{
    private const string UnknownLicense = "licença não conferida";

    /// <summary>Things the program downloads when needed, one line per repository.</summary>
    public static IReadOnlyList<CreditLine> Downloaded()
    {
        var raw = new List<CreditLine>();

        foreach (var app in AppRecipeSet.LoadDefault().Apps)
        {
            var (address, license) = ParseSource(app.Source);
            var owner = OwnerOf(address) ?? address;
            raw.Add(new CreditLine(app.Title, owner, RepositoryOf(app.ReleaseApi ?? app.Url) ?? address, license));
        }

        var art = ArtSourceConfig.LoadDefault();
        foreach (var credit in art.Credits ?? [])
        {
            var url = credit.Use switch
            {
                "FullSetPattern" => art.FullSetPattern,
                "Ps1FullSetPattern" => art.Ps1FullSetPattern,
                "FrontFallbackPattern" => art.FrontFallbackPattern,
                "TitleList" => TitleDatabase.DefaultUrl,
                _ => null,
            };
            var address = RepositoryOf(url)
                ?? throw new InvalidOperationException($"art-sources.json: crédito sem endereço ({credit.Use}).");
            raw.Add(new CreditLine(credit.What, credit.Owner, address, credit.License));
        }

        foreach (var asset in Ps1AssetConfig.LoadDefault().Assets)
        {
            var address = RepositoryOf(asset.Url)
                ?? throw new InvalidOperationException($"ps1-sources.json: crédito sem endereço ({asset.Name}).");
            raw.Add(new CreditLine(asset.What ?? asset.Name, asset.Owner ?? "", address, asset.License ?? UnknownLicense));
        }

        if (CheatCredit(CheatSourceConfig.LoadDefault()) is { } cheats) raw.Add(cheats);

        raw.Add(new CreditLine("Temas do OPL", "ThemeLab PS; cada tema mostra o autor dele", ThemeCatalog.Address.Host,
            "CC BY 4.0 nos temas do site; não informada nos temas de fãs"));

        return raw
            .GroupBy(l => l.Address, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First() with
            {
                What = string.Join(", ", g.Select(l => l.What).Distinct()),
                Owner = string.Join("; ", g.Select(l => l.Owner).Distinct()),
                License = string.Join("; ", g.Select(l => l.License).Distinct()),
            })
            .ToList();
    }

    /// <summary>The widescreen cheat collection; null while it is switched off.</summary>
    internal static CreditLine? CheatCredit(CheatSourceConfig config) => !config.Enabled ? null
        : new CreditLine(config.What, config.Owner, RepositoryOf(config.WidePattern)
            ?? throw new InvalidOperationException("cheat-sources.json: crédito sem endereço."), config.License);

    /// <summary>Libraries that ship inside the program.</summary>
    public static IReadOnlyList<CreditLine> Bundled() =>
    [
        new("FatFs (formatação FAT32 acima de 32 GB, traduzida para C#)", "ChaN",
            "github.com/abbrev/fatfs", "licença própria (só pede manter o aviso)"),
        new("CommunityToolkit.Mvvm (base da tela)", "Microsoft / .NET Foundation",
            "github.com/CommunityToolkit/dotnet", "MIT"),
        new("SharpCompress (abre os arquivos .7z dos apps)", "Adam Hathcock",
            "github.com/adamhathcock/sharpcompress", "MIT"),
        new("System.Management (lê os discos do Windows)", "Microsoft",
            "github.com/dotnet/dotnet", "MIT"),
        new(".NET (base do programa)", "Microsoft",
            "github.com/dotnet/dotnet", "MIT"),
        new("WPF (janelas do programa)", "Microsoft",
            "github.com/dotnet/wpf", "MIT"),
    ];

    /// <summary>"github.com/owner/repo" from a raw, API or release address; null if it is not a GitHub one.</summary>
    internal static string? RepositoryOf(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var skip = uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        if (uri.Host is not ("raw.githubusercontent.com" or "api.github.com" or "github.com")) return null;
        return parts.Length >= skip + 2 ? $"github.com/{parts[skip]}/{parts[skip + 1]}" : null;
    }

    private static string? OwnerOf(string address)
    {
        var parts = address.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? parts[1] : null;
    }

    /// <summary>Splits "github.com/o/r (licença X)" into the address and the license text.</summary>
    private static (string Address, string License) ParseSource(string source)
    {
        var m = SourceRegex().Match(source);
        if (!m.Success) return (source.Trim(), UnknownLicense);
        var note = m.Groups["note"].Value.Trim();
        const string prefix = "licença ";
        return (m.Groups["addr"].Value.Trim(), note.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? note[prefix.Length..] : note);
    }

    [GeneratedRegex(@"^(?<addr>[^(]+)\((?<note>[^)]+)\)\s*$")]
    private static partial Regex SourceRegex();
}
