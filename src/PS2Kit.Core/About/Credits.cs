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
    private static string UnknownLicense => Texts.Credits_UnknownLicense;

    /// <summary>Things the program downloads when needed, one line per repository.</summary>
    /// <param name="withSuperNintendo">False while the Super Nintendo section is hidden: its emulator is not named.</param>
    public static IReadOnlyList<CreditLine> Downloaded(bool withSuperNintendo = true)
    {
        var raw = new List<CreditLine>();

        foreach (var app in AppRecipeSet.LoadDefault().Apps)
            if (withSuperNintendo || !app.Id.Equals(Snes.SnesEmulator.RecipeId, StringComparison.OrdinalIgnoreCase)) raw.Add(ForApp(app));

        var art = ArtSourceConfig.LoadDefault();
        foreach (var credit in art.Credits ?? [])
        {
            var url = credit.Use switch
            {
                "FullSetPattern" => art.FullSetPattern,
                "Ps1FullSetPattern" => art.Ps1FullSetPattern,
                "FrontFallbackPattern" => art.FrontFallbackPattern,
                "TitleList" => TitleDatabase.DefaultUrl,
                "OtherConsoleCoverPattern" => art.OtherConsoleCoverPattern,
                _ => null,
            };
            // One repository per console under one organisation: the credit names the organisation.
            var address = (credit.Use == "OtherConsoleCoverPattern" ? OrganisationOf(url) : RepositoryOf(url))
                ?? throw new InvalidOperationException(TextFormat.With(Texts.Credits_Downloaded, credit.Use));
            raw.Add(new CreditLine(credit.What, credit.Owner, address, credit.License));
        }

        foreach (var asset in Ps1AssetConfig.LoadDefault().Assets)
        {
            var address = RepositoryOf(asset.Url)
                ?? throw new InvalidOperationException(TextFormat.With(Texts.Credits_Downloaded2, asset.Name));
            raw.Add(new CreditLine(asset.What ?? asset.Name, asset.Owner ?? "", address, asset.License ?? UnknownLicense));
        }

        if (CheatCredit(CheatSourceConfig.LoadDefault()) is { } cheats) raw.Add(cheats);

        raw.Add(new CreditLine(Texts.Credits_Downloaded3, Texts.Credits_Downloaded4, ThemeCatalog.Address.Host,
            Texts.Credits_Downloaded5));

        // The lists of originals ("Conferir as cópias"), downloaded only when the person asks: from the RomListKind addresses.
        raw.Add(new CreditLine(Texts.Credits_RomLists, Texts.Credits_RomListsOwner,
            RepositoryOf(Redump.RomListKind.Ps2.LibretroUrl) ?? throw new InvalidOperationException(Texts.Credits_RomListsOwner), "CC BY-SA 4.0"));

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

    /// <summary>
    /// The credit of one recipe. The address is the repository it is downloaded from, except for a <see cref="AppKind.Part"/>:
    /// that one may come from the release of the app it goes with (Neutrino from NHDDL's), so its own project, written in
    /// <c>Source</c>, gets the credit.
    /// </summary>
    internal static CreditLine ForApp(AppRecipe app)
    {
        var (address, license) = ParseSource(app.Source);
        var owner = OwnerOf(address) ?? address;
        var repository = app.Kind == AppKind.Part ? address : RepositoryOf(app.ReleaseApi ?? app.Url) ?? address;
        return new CreditLine(app.Title, owner, repository, license);
    }

    /// <summary>The widescreen cheat collection; null while it is switched off.</summary>
    internal static CreditLine? CheatCredit(CheatSourceConfig config) => !config.Enabled ? null
        : new CreditLine(config.What, config.Owner, RepositoryOf(config.WidePattern)
            ?? throw new InvalidOperationException(Texts.Credits_CheatCredit), config.License);

    /// <summary>Libraries that ship inside the program.</summary>
    public static IReadOnlyList<CreditLine> Bundled() =>
    [
        new(Texts.Credits_Bundled, "ChaN",
            Texts.Credits_Bundled2, Texts.Credits_Bundled3),
        new(Texts.Credits_Bundled4, "Microsoft / .NET Foundation",
            Texts.Credits_Bundled5, "MIT"),
        new(Texts.Credits_Bundled6, "Adam Hathcock",
            Texts.Credits_Bundled7, "MIT"),
        new(Texts.Credits_Bundled8, "Microsoft",
            Texts.Credits_Bundled9, "MIT"),
        new(Texts.Credits_Bundled10, "Microsoft",
            Texts.Credits_Bundled9, "MIT"),
        new(Texts.Credits_Bundled11, "Microsoft",
            Texts.Credits_Bundled12, "MIT"),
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

    /// <summary>"github.com/owner" from a raw address whose repository is a placeholder (<c>{repo}</c>); null otherwise.</summary>
    internal static string? OrganisationOf(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host != "raw.githubusercontent.com") return null;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && Uri.UnescapeDataString(parts[1]) == "{repo}" ? $"github.com/{parts[0]}" : null;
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
