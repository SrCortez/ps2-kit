using System.IO.Compression;

namespace PS2Kit.Core.Ps1;

/// <summary>Finds the PS1 game inside a .zip. Shared by the library (listing and size) and the installer (writing).</summary>
internal static class Ps1Zip
{
    public const string WithoutGame = "Este .zip não tem um jogo de PS1 em .cue/.bin.";

    /// <summary>
    /// The only .cue of the zip and its BIN entries in CUE order, or null when the zip does not hold exactly one .cue
    /// with all its BINs. A BIN is looked up by its path relative to the .cue, then by its name anywhere in the zip.
    /// A CUE that cannot be understood throws <see cref="Ps1FormatException"/>.
    /// </summary>
    public static (CueSheet Cue, List<ZipArchiveEntry> Bins)? FindGame(ZipArchive zip)
    {
        var files = zip.Entries.Where(z => z.Name.Length > 0).ToList(); // folders have an empty name
        var cues = files.Where(z => z.Name.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)).ToList();
        if (cues.Count != 1) return null;

        string text;
        using (var reader = new StreamReader(cues[0].Open()))
            text = reader.ReadToEnd();
        var cue = CueParser.Parse(text);

        var cueFull = cues[0].FullName.Replace('\\', '/');
        var cueDir = cueFull.Contains('/') ? cueFull[..(cueFull.LastIndexOf('/') + 1)] : "";
        var bins = new List<ZipArchiveEntry>(cue.Files.Count);
        foreach (var name in cue.Files)
        {
            var wanted = cueDir + name.Replace('\\', '/');
            var bin = files.FirstOrDefault(z => z.FullName.Replace('\\', '/').Equals(wanted, StringComparison.OrdinalIgnoreCase))
                      ?? files.FirstOrDefault(z => z.Name.Equals(Path.GetFileName(name), StringComparison.OrdinalIgnoreCase));
            if (bin is null) return null;
            bins.Add(bin);
        }
        return (cue, bins);
    }
}
