using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Snes;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// One ROM of the person's folder in the Super Nintendo section: the box, the name OPL will show (changed with Renomear), the
/// file, its size, a cover and a translation chosen for it, whether it is already on the stick and why it cannot be written.
/// </summary>
public sealed partial class SnesRow : ObservableObject
{
    public SnesRow(SnesRomInfo rom)
    {
        Rom = rom;
        Title = rom.Problem is null ? SnesNames.SuggestTitle(rom) : rom.FileName;
        Selected = rom.Problem is null;
    }

    public SnesRomInfo Rom { get; }

    /// <summary>A ROM with a problem is never written: its box stays off.</summary>
    public bool CanSelect => Rom.Problem is null;

    [ObservableProperty] public partial bool Selected { get; set; }

    partial void OnSelectedChanging(bool value)
    {
        if (value && !CanSelect) throw new InvalidOperationException(Rom.Problem);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Accessible))]
    public partial string Title { get; set; }

    public string FileName => Rom.FileName;

    public string SizeText => Rom.Problem is null ? Format.Size(Rom.FileBytes) : "—";

    /// <summary>An image of the computer, written as the cover together with the game.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCover), nameof(CoverText))]
    public partial string? CoverPath { get; set; }

    /// <summary>Already on the stick with a cover (set after each reading of the stick).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCover), nameof(CoverText))]
    public partial bool CoverOnStick { get; set; }

    public bool HasCover => CoverPath is not null || CoverOnStick;

    public string CoverText => HasCover ? "✓" : "—";

    /// <summary>A translation patch of the computer (or of the catalogue, in the program's cache), applied to a copy that goes to the stick.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial string? PatchPath { get; set; }

    // ---- the catalogue of translations (stage 15)

    /// <summary>The translations of the catalogue for this ROM (by its CRC32 without copier header), the best first.</summary>
    public IReadOnlyList<SnesOffer> Offers { get; private set; } = [];

    public bool HasOffers => Offers.Count > 0;

    /// <summary>
    /// The translation of the catalogue the buttons act on; the best one until the person picks another. Never empty while there
    /// are offers: a list box that lets go of its item when the line changes does not take the choice away.
    /// </summary>
    public SnesOffer? SelectedOffer
    {
        get;
        set
        {
            if (value is null && Offers.Count > 0)
            {
                OnPropertyChanged();   // the box shows the kept choice again
                return;
            }
            SetProperty(ref field, value);
        }
    }

    /// <summary>The translation of the catalogue whose patch is <see cref="PatchPath"/>; null for a file of the computer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TranslationText))]
    public partial CatalogTranslation? ChosenTranslation { get; set; }

    /// <summary>The read-me that came with <see cref="ChosenTranslation"/> (null when there was none).</summary>
    public string? ReadMe { get; set; }

    internal void SetOffers(IReadOnlyList<CatalogTranslation> translations)
    {
        var keep = SelectedOffer?.Translation;
        Offers = translations.Select(t => new SnesOffer(t)).ToList();
        OnPropertyChanged(nameof(Offers));
        OnPropertyChanged(nameof(HasOffers));
        OnPropertyChanged(nameof(TranslationText));
        SelectedOffer = Offers.FirstOrDefault(o => o.Translation == keep) ?? Offers.FirstOrDefault();
    }

    /// <summary>The "Tradução" column: the translation in use, or the best of the catalogue (and how many more), or "—".</summary>
    public string TranslationText
    {
        get
        {
            if (ChosenTranslation is { } chosen) return string.Format(Format.Culture, Strings.Snes_TranslationInUse, chosen.Group);
            if (Offers.Count == 0) return "—";
            var best = Offers[0].Translation;
            var text = best.Download is null ? Strings.Snes_TranslationOnSite
                : best.Progress is { } p ? string.Format(Format.Culture, Strings.Snes_TranslationAvailable, best.Group, p)
                : string.Format(Format.Culture, Strings.Snes_TranslationAvailableNoProgress, best.Group);
            return Offers.Count == 1 ? text : string.Format(Format.Culture, Strings.Snes_TranslationMore, text, Offers.Count - 1);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial bool OnStick { get; set; }

    public string? Problem => Rom.Problem;

    /// <summary>What the No-Intro list says of this image (null: not compared yet, or no list).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial PS2Kit.Core.Redump.RedumpVerdict? ListVerdict { get; set; }

    /// <summary>The last column: the problem, or the translation and whether it is on the stick.</summary>
    public string StateText
    {
        get
        {
            if (Problem is not null) return Problem;
            var listed = ListVerdict switch
            {
                PS2Kit.Core.Redump.RedumpVerdict.Known => Strings.Snes_StateOriginal,
                PS2Kit.Core.Redump.RedumpVerdict.Different => Strings.Snes_StateNotOriginal,
                _ => null,
            };
            var parts = new[] { listed, PatchPath is null ? null : Strings.Snes_StateTranslation, OnStick ? Strings.Snes_StateOnStick : null }
                .Where(t => t is not null).ToList();
            return parts.Count == 0 ? "—" : string.Join(" · ", parts);
        }
    }

    private string Accessible => $"{Title}, {FileName}";

    /// <summary>What a screen reader says for the line.</summary>
    public override string ToString() => Problem is null ? $"{Title}, {FileName}, {SizeText}" : $"{FileName}, {Problem}";
}

/// <summary>One translation of the catalogue offered for a ROM, as the list of the section shows it.</summary>
public sealed class SnesOffer(CatalogTranslation translation)
{
    public CatalogTranslation Translation { get; } = translation;

    /// <summary>Downloaded by the program (the group authorized and the address follows the rules); otherwise only the site.</summary>
    public bool CanDownload => Translation.Download is not null;

    /// <summary>"Grupo, versão 1.0, 100%", or "… — só no site do grupo".</summary>
    public string Text
    {
        get
        {
            var parts = new List<string> { Translation.Group };
            if (Translation.Version is { } v) parts.Add(string.Format(Format.Culture, Strings.Snes_OfferVersion, v));
            if (Translation.Progress is { } p) parts.Add($"{p}%");
            var text = string.Join(", ", parts);
            return CanDownload ? text : $"{text} — {Strings.Snes_OfferOnlySite}";
        }
    }

    public override string ToString() => Text;
}

/// <summary>One Super Nintendo game of this program on the stick.</summary>
public sealed class SnesStickRow(SnesInstalled game)
{
    public SnesInstalled Game { get; } = game;

    public string Title => Game.Title;

    public string FileName => Game.RomFileName;

    public string SizeText => Game.RomBytes > 0 ? Format.Size(Game.RomBytes) : Strings.Snes_RomMissing;

    public string CoverText => Game.HasCover ? "✓" : "—";

    public string SaveText => Game.SavePath is null ? "—" : "✓";

    public override string ToString() => $"{Title}, {FileName}";
}
