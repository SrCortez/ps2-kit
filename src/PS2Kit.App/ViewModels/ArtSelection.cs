using PS2Kit.App.Services;
using PS2Kit.Core.Art;

namespace PS2Kit.App.ViewModels;

/// <summary>Art the user chose by hand: downloaded options and images from the computer, by slot.</summary>
public sealed record ArtSelection(IReadOnlyDictionary<ArtType, ArtOption> Chosen, IReadOnlyDictionary<ArtType, string> LocalImages,
    IReadOnlySet<ArtType>? Deleted = null)
{
    public IEnumerable<ArtType> Slots => Chosen.Keys.Concat(LocalImages.Keys);

    /// <summary>Writes the selection to the drive. Returns the slots that could not be written; only cancellation throws.</summary>
    public async Task<IReadOnlyList<ArtType>> ApplyAsync(IArtService art, string artKey, string driveRoot, CancellationToken ct)
    {
        var missing = new List<ArtType>();
        if (Chosen.Count > 0)
            missing.AddRange((await art.InstallAsync(artKey, driveRoot, Chosen, ct)).Missing);
        foreach (var (slot, path) in LocalImages)
        {
            ct.ThrowIfCancellationRequested();
            try { await art.InstallLocalAsync(artKey, driveRoot, slot, path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { missing.Add(slot); }
        }
        foreach (var slot in Deleted ?? new HashSet<ArtType>())
        {
            ct.ThrowIfCancellationRequested();
            try { art.DeleteFromDrive(artKey, driveRoot, slot); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { missing.Add(slot); }
        }
        return missing;
    }
}

/// <summary>pt-BR names of the art slots, in the order the art picker shows them.</summary>
public static class ArtLabels
{
    public static readonly ArtType[] Order =
        [ArtType.COV, ArtType.COV2, ArtType.LAB, ArtType.ICO, ArtType.LGO, ArtType.SCR, ArtType.SCR2, ArtType.BG];

    public static string Of(ArtType slot) => slot switch
    {
        ArtType.COV => Strings.Art_COV,
        ArtType.COV2 => Strings.Art_COV2,
        ArtType.LAB => Strings.Art_LAB,
        ArtType.ICO => Strings.Art_ICO,
        ArtType.LGO => Strings.Art_LGO,
        ArtType.SCR => Strings.Art_SCR,
        ArtType.SCR2 => Strings.Art_SCR2,
        ArtType.BG => Strings.Art_BG,
        _ => slot.ToString(),
    };

    /// <summary>"Frente, Fundo" in the picker order.</summary>
    public static string Join(IEnumerable<ArtType> slots)
    {
        var set = slots.ToHashSet();
        return string.Join(", ", Order.Where(set.Contains).Select(Of));
    }
}
