using System.IO.Compression;

namespace PS2Kit.Core.Ps1;

/// <summary>Finds the PS1 game inside a .zip. Shared by the library (listing and size) and the installer (writing).</summary>
internal static class Ps1Zip
{
    public static string WithoutGame => Texts.Ps1Zip_WithoutGame;

    /// <summary>
    /// The only .cue of the zip and its BIN entries in CUE order, or null when the zip does not hold exactly one .cue
    /// (or has no image beside it). A BIN is looked up by its path relative to the .cue, then by its name anywhere in
    /// the zip (two of that name is doubt); failing that, by the rule of <see cref="CueFiles"/> among the files of the
    /// .cue's folder, and then <c>Note</c> says which files were used. A zip is a package of one game: its only image
    /// may be guessed, when no other .cue or .ccd and no other image is in it. A CUE that cannot be understood, or whose
    /// BINs are in doubt, throws <see cref="Ps1FormatException"/>.
    /// </summary>
    public static (CueSheet Cue, List<ZipArchiveEntry> Bins, string? Note)? FindGame(ZipArchive zip)
    {
        var files = zip.Entries.Where(z => z.Name.Length > 0).ToList(); // folders have an empty name
        var cues = files.Where(z => z.Name.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)).ToList();
        if (cues.Count != 1) return null;
        if (cues[0].Length > CueFiles.MaxSheetBytes) throw new Ps1FormatException(CueFiles.TooBigSheetText(".cue"));

        string text;
        using (var reader = new StreamReader(cues[0].Open()))
            text = reader.ReadToEnd();
        var cue = CueParser.Parse(text);
        var stem = Path.GetFileNameWithoutExtension(cues[0].Name);

        var cueFull = cues[0].FullName.Replace('\\', '/');
        var cueDir = cueFull.Contains('/') ? cueFull[..(cueFull.LastIndexOf('/') + 1)] : "";
        var bins = new List<ZipArchiveEntry>(cue.Files.Count);
        var corrected = false;
        foreach (var name in cue.Files)
        {
            var wanted = cueDir + name.Replace('\\', '/');
            var bin = files.FirstOrDefault(z => z.FullName.Replace('\\', '/').Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (bin is null)
            {
                var last = CueFiles.LastName(name);
                var hits = files.Where(z => z.Name.Equals(last, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count > 1) throw new Ps1FormatException(CueFiles.UnsureText(last, stem, cue.Files.Count));
                bin = hits.FirstOrDefault();
                corrected = true;
            }
            if (bin is null) return Guess(cue, stem, cueDir, files);
            bins.Add(bin);
        }
        return (cue, bins, corrected ? CueFiles.NoteFor(bins.Select(b => b.Name).ToList(), inZip: true) : null);
    }

    /// <summary>Rules 2 to 4 of <see cref="CueFiles"/> among the files in the same folder of the zip as the .cue.</summary>
    private static (CueSheet, List<ZipArchiveEntry>, string?)? Guess(CueSheet cue, string stem, string cueDir,
        List<ZipArchiveEntry> files)
    {
        var beside = files.Where(z =>
        {
            var full = z.FullName.Replace('\\', '/');
            return full.StartsWith(cueDir, StringComparison.OrdinalIgnoreCase) && !full[cueDir.Length..].Contains('/');
        }).ToList();
        if (!beside.Any(z => CueFiles.IsImage(z.Name))) return null;   // no image at all: there is no game here

        // One game only: one sheet (no .ccd either) and one image in the whole zip.
        var packGuess = !files.Any(z => CueFiles.IsCcd(z.Name)) && files.Count(z => CueFiles.IsImage(z.Name)) == 1;
        var candidates = beside.Select(z => new CueCandidate(z.Name, z.Length)).ToList();
        var pick = CueFiles.Pick(cue, stem, packGuess, candidates);
        if (pick is null)
        {
            var missing = cue.Files.FirstOrDefault(n => !beside.Any(z => z.Name.Equals(CueFiles.LastName(n), StringComparison.OrdinalIgnoreCase)))
                          ?? cue.Files[0];
            throw new Ps1FormatException(CueFiles.UnsureText(CueFiles.LastName(missing), stem, cue.Files.Count));
        }
        var bins = pick.Select(i => beside[i]).ToList();
        return (cue, bins, CueFiles.NoteFor(bins.Select(b => b.Name).ToList(), inZip: true));
    }
}
