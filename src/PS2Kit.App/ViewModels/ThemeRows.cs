using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Themes;

namespace PS2Kit.App.ViewModels;

/// <summary>One theme of the stick, as a line of the list.</summary>
public sealed record StickThemeRow(StickTheme Theme)
{
    public string Name => Theme.Name;
    public string SizeText => ThemeCard.SizeOf(Theme.Bytes);

    public string StateText => Theme.State switch
    {
        ThemeState.Ready => Strings.Themes_Ready,
        ThemeState.NoConfig => Strings.Themes_NoConfig,
        _ => Strings.Themes_NotListed,
    };

    /// <summary>What the screen reader says for the line (without it, the record's own text with every field).</summary>
    public override string ToString() => $"{Name}, {StateText}";
}

/// <summary>One theme of ThemeLab PS, as a card: picture, who made it and whether it is already on the stick.</summary>
public sealed partial class ThemeCard(CatalogTheme theme) : ObservableObject
{
    public CatalogTheme Theme { get; } = theme;
    public string Name => Theme.Name;
    public string Comment => Theme.Comment;

    /// <summary>What the screen reader says for the card, instead of the type name.</summary>
    public override string ToString() => Name;

    public string Credit => string.Format(Format.Culture, Strings.Themes_Credit,
        Theme.Author is { } author ? string.Format(Format.Culture, Strings.Themes_By, author) : Strings.Themes_NoAuthor,
        Theme.License ?? Strings.Themes_NoLicense);

    public string Details => Theme.Genre.Length == 0 ? SizeOf(Theme.Size) : string.Format(Format.Culture, Strings.Themes_Credit, Theme.Genre, SizeOf(Theme.Size));

    /// <summary>Only when the site itself says it was not seen on a console yet.</summary>
    public string Notice => Theme.Checked == false ? Strings.Themes_NotChecked : "";

    public bool HasPage => Theme.Page is not null;

    /// <summary>For the screen reader: the buttons of all cards look the same.</summary>
    public string PutName => string.Format(Format.Culture, Strings.Themes_PutName, Name);
    public string PageName => string.Format(Format.Culture, Strings.Themes_PageName, Name);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoPreview))]
    public partial ImageSource? Preview { get; set; }

    public bool HasNoPreview => Preview is null;

    [ObservableProperty] public partial bool IsOnStick { get; set; }

    /// <summary>The folder it gets in THM. The catalogue tells it for the site's own; for the others it is a guess until the zip is opened.</summary>
    internal string Folder { get; set; } = theme.Folder ?? ThemeCandidate.Prefix + theme.Name;

    /// <summary>"0,5 MB": themes are small, so one decimal.</summary>
    internal static string SizeOf(long bytes) => string.Format(Format.Culture, Strings.Themes_Size, Math.Max(0.1, bytes / (1024d * 1024)));

    /// <summary>The picture, small enough for the card and usable by any thread; null when the bytes are not one.</summary>
    internal static ImageSource? Decode(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 480;
            image.StreamSource = new MemoryStream(bytes, writable: false);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;   // WPF throws several types for a broken picture; the card shows its placeholder
        }
    }
}
