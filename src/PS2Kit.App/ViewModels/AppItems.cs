using PS2Kit.Core.Apps;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.ViewModels;

/// <summary>One line of "No pendrive" in the Apps tab. Dates come from the versions of the app, never from the file dates of a download.</summary>
public sealed class StickAppRow(StickApp app)
{
    public StickApp App { get; } = app;

    public string Title => App.Title;

    /// <summary>The folder in <c>APPS</c>; null for an app that only lives in <c>conf_apps.cfg</c>.</summary>
    public string? FolderName => App.Folder is null ? null : Path.GetFileName(App.Folder.TrimEnd('\\', '/'));

    public string Boot => App.Boot;

    public bool CanUpdate => App.State == AppState.UpdateAvailable;

    public string StateText => App.State switch
    {
        AppState.UpToDate => Strings.Apps_StateUpToDate,
        AppState.UpdateAvailable => App.InstalledDate is { } installed && App.NewDate is { } news
            ? string.Format(Format.Culture, Strings.Apps_StateUpdate, DateText(installed), DateText(news))
            : Strings.Apps_StateUpdateNoDate,
        AppState.UnknownVersion => Strings.Apps_StateUnknown,
        AppState.OwnApp => Strings.Apps_StateOwn,
        // The tested version is the "new" one of this line: what Reinstalar would bring.
        AppState.NewerThanTested => string.IsNullOrWhiteSpace(App.NewVersion)
            ? Strings.Apps_StateNewerThanTestedNoVersion
            : string.Format(Format.Culture, Strings.Apps_StateNewerThanTested, App.NewVersion),
        _ => Strings.Apps_StateOnlyConf,
    };

    private static string DateText(DateTimeOffset date) => date.ToString("dd'/'MM'/'yyyy", Format.Culture);

    /// <summary>What a screen reader says for the line: without it, it reads the name of this class.</summary>
    public override string ToString() => $"{Title}, {StateText}";
}

/// <summary>One line of "Instalar" in the Apps tab.</summary>
public sealed class CatalogRow(CatalogEntry entry, TargetFileSystem? fileSystem = null)
{
    public CatalogEntry Entry { get; } = entry;

    public string AppId => Entry.Recipe.Id;
    public string Title => Entry.Recipe.Title;
    // In the language of the program when there is a text for this app; the one of the list of apps (Portuguese) otherwise.
    public string Summary => Localized("AppSummary_") ?? Entry.Recipe.Summary;
    public string Source => Localized("AppSource_") ?? Entry.Recipe.Source;

    private string? Localized(string prefix) =>
        Strings.ResourceManager.GetString(prefix + Entry.Recipe.Id.ToLowerInvariant().Replace('-', '_'), Strings.Culture);

    /// <summary>
    /// The version "Instalar" brings ("Versão 1.2.0 Beta 2271 (de 03/12/2026)"), followed by "versão testada" when it is the one
    /// tried with this PS2 Kit; the installed one while no release is known; null when neither is.
    /// The installed state of each app stays in the "No pendrive" list.
    /// </summary>
    public string? VersionText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Entry.Latest))
            {
                var date = Entry.LatestDate?.ToString("dd'/'MM'/'yyyy", Format.Culture);
                var text = date is null || Entry.Latest.Contains(date, StringComparison.Ordinal)
                    ? string.Format(Format.Culture, Strings.Apps_Version, Entry.Latest)
                    : string.Format(Format.Culture, Strings.Apps_VersionDated, Entry.Latest, date);
                if (Entry.Rebuilt) return string.Format(Format.Culture, Strings.Apps_VersionRebuilt, text);
                return Entry.Tested ? string.Format(Format.Culture, Strings.Apps_VersionTested, text) : text;
            }
            return string.IsNullOrWhiteSpace(Entry.Version) ? null : string.Format(Format.Culture, Strings.Apps_Version, Entry.Version);
        }
    }

    /// <summary>A short warning under the line (Cheat Device on an exFAT stick, what NHDDL does not list); null when there is none.</summary>
    public string? Note => AppId.ToLowerInvariant() switch
    {
        "cheatdevice" when fileSystem == TargetFileSystem.ExFat => Strings.Apps_CheatExFatNote,
        "nhddl" => Strings.Apps_NhddlNote,
        _ => null,
    };

    public bool HasNote => Note is not null;

    /// <summary>What a screen reader says for the line: without it, it reads the name of this class.</summary>
    public override string ToString() => VersionText is { } version ? $"{Title}, {version}" : Title;

    public string ActionText => Entry.OnStick ? Strings.Apps_Reinstall : Strings.Apps_Install;

    /// <summary>OPL has the "Com o idioma português" box.</summary>
    public bool IsOpl => AppId.Equals("opl", StringComparison.OrdinalIgnoreCase);

    /// <summary>Shows the language box: only on the OPL line, and not in English (the OPL already starts in English).</summary>
    public bool OffersLanguage => IsOpl && OplLanguage.IsOffered;
}
