using System.Text.RegularExpressions;

namespace PS2Kit.Core.Ps1;

/// <summary>A file that may belong to a CUE: its name (no folder) and size.</summary>
internal readonly record struct CueCandidate(string Name, long Length);

/// <param name="Paths">Full paths, one per FILE of the sheet and in its order.</param>
/// <param name="Corrected">The names in the sheet were wrong and the files were found by another rule.</param>
public sealed record CueDisc(CueSheet Sheet, IReadOnlyList<string> Paths, bool Corrected);

/// <summary>
/// The one rule that finds the files of a .cue (design of stage 10, section 3.2). The list, the code reader and the
/// writing all go through it, so the list can never accept a game that the writing then refuses. The .cue itself is
/// never changed, and nothing outside its folder is looked at.
/// </summary>
public static partial class CueFiles
{
    /// <summary>The note of a corrected game: the files used, by name (from a folder, or from inside the .zip).</summary>
    public static string NoteFor(IReadOnlyList<string> names, bool inZip = false)
    {
        var quoted = names.Select(n => $"\"{n}\"").ToList();
        var list = quoted.Count == 1 ? quoted[0] : string.Join(", ", quoted.Take(quoted.Count - 1)) + Texts.CueFiles_And + quoted[^1];
        var where = inZip ? (names.Count == 1 ? Texts.CueFiles_NoteFor : Texts.CueFiles_NoteFor2)
            : (names.Count == 1 ? Texts.CueFiles_NoteFor3 : Texts.CueFiles_NoteFor4);
        var what = names.Count == 1 ? Texts.CueFiles_OneFile : Texts.CueFiles_Files;
        return TextFormat.With(Texts.CueFiles_NoteFor5, what, list, where);
    }

    /// <summary>In doubt: what the .cue asks for, and the way out (the name that this rule always finds).</summary>
    public static string UnsureText(string name, string cueStem, int files) =>
        TextFormat.With(Texts.CueFiles_UnsureText, name) +
        (files <= 1
            ? TextFormat.With(Texts.CueFiles_UnsureText2, cueStem)
            : TextFormat.With(Texts.CueFiles_UnsureText3, cueStem));

    /// <summary>A corrected sheet would take a file that another sheet of the folder also uses.</summary>
    public static string SharedText(string name) =>
        TextFormat.With(Texts.CueFiles_SharedText, name);

    /// <summary>A .cue or .ccd is a few KB; a big one is some other file with that name.</summary>
    public const long MaxSheetBytes = 256 * 1024;

    internal static string TooBigSheetText(string ext) =>
        TextFormat.With(Texts.CueFiles_TooBigSheetText, ext);

    /// <summary>The text of a .cue or .ccd, refused when it is larger than <see cref="MaxSheetBytes"/>.</summary>
    internal static string ReadSheet(string path)
    {
        if (new FileInfo(path).Length > MaxSheetBytes)
            throw new Ps1FormatException(TooBigSheetText(Path.GetExtension(path).ToLowerInvariant()));
        return File.ReadAllText(path);
    }

    internal static string MissingText(string name) =>
        TextFormat.With(Texts.CueFiles_MissingText, name);

    [GeneratedRegex(@"\(Track\s*0*(?<n>\d+)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrackTag();

    /// <summary>
    /// Opens a .cue (or a .ccd) and finds its files in the same folder. Never changes the sheet.
    /// Throws <see cref="Ps1FormatException"/>: the sheet is bad, or its files are missing or in doubt.
    /// </summary>
    public static CueDisc Open(string cuePath)
    {
        if (IsCcd(cuePath)) return OpenCcd(cuePath);
        var sheet = CueParser.Parse(ReadSheet(cuePath));
        return Find(cuePath, sheet);
    }

    internal static bool IsCcd(string path) => Path.GetExtension(path).Equals(".ccd", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A .ccd uses only the .img with its own name: nothing else proves which image is its. The positions of the sheet
    /// must fall inside the .img (the size in whole sectors is checked by the VCD header).
    /// </summary>
    private static CueDisc OpenCcd(string ccdPath)
    {
        var stem = Path.GetFileNameWithoutExtension(ccdPath);
        var sheet = CcdParser.Parse(ReadSheet(ccdPath), stem + ".img");
        var folder = Path.GetDirectoryName(Path.GetFullPath(ccdPath))!;
        var named = Directory.EnumerateFiles(folder).Where(p =>
            Path.GetExtension(p).Equals(".img", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileNameWithoutExtension(p).Equals(stem, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Count != 1) throw new Ps1FormatException(CcdParser.MissingImgText);

        var img = named[0];
        sheet = sheet with { Files = [Path.GetFileName(img)] };
        var size = new FileInfo(img).Length;
        var whole = size > 0 && size % VcdHeader.SectorSize == 0;
        if (whole && !Fits(sheet, [size])) throw new Ps1FormatException(CcdParser.MalformedText);
        return new CueDisc(sheet, [img], false);
    }

    /// <summary>Rule 1 (as written), then rules 2 to 4 over the files of the folder of <paramref name="sheetPath"/>.</summary>
    internal static CueDisc Find(string sheetPath, CueSheet sheet)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(sheetPath))!;
        var asWritten = sheet.Files.Select(f => CueParser.Resolve(folder, f)).ToList();
        if (asWritten.All(p => p is not null)) return new CueDisc(sheet, asWritten!, false);

        var missing = sheet.Files[asWritten.FindIndex(p => p is null)];
        var paths = Directory.EnumerateFiles(folder).ToList();
        var files = paths.Select(p => new CueCandidate(Path.GetFileName(p), new FileInfo(p).Length)).ToList();
        var stem = Path.GetFileNameWithoutExtension(sheetPath);

        var pick = Pick(sheet, stem, packGuess: false, files);
        if (pick is not null) return new CueDisc(sheet, pick.Select(i => paths[i]).ToList(), true);
        throw new Ps1FormatException(files.Any(f => IsImage(f.Name))
            ? UnsureText(LastName(missing), stem, sheet.Files.Count)
            : MissingText(missing));
    }

    /// <summary>
    /// Rules 2 to 4 of the design over plain names (a folder or a zip). One index per FILE, or null when in doubt. Only a
    /// name proves the link: the name written in the sheet, the name of the sheet, or its name with "(Track N)".
    /// <paramref name="packGuess"/>: a package of one game with one sheet and one image; that image may be used.
    /// </summary>
    internal static IReadOnlyList<int>? Pick(CueSheet sheet, string cueStem, bool packGuess, IReadOnlyList<CueCandidate> files)
    {
        // Rule 2: only the last name (a path of another computer, or a folder that is not there).
        var byName = new List<int>(sheet.Files.Count);
        foreach (var name in sheet.Files)
        {
            var last = LastName(name);
            var hits = Indexes(files, f => f.Name.Equals(last, StringComparison.OrdinalIgnoreCase));
            if (hits.Count != 1) { byName = null; break; }
            byName.Add(hits[0]);
        }
        if (byName is not null && Distinct(byName)) return byName;

        // Rules 3 and 4 guess: they hold only when the sizes and the positions of the sheet fit the files.
        var guess = sheet.Files.Count == 1 ? ByCueName(cueStem, packGuess, files) : ByTrack(sheet, cueStem, files);
        return guess is not null && Distinct(guess) && Fits(sheet, guess.Select(i => files[i].Length).ToList()) ? guess : null;
    }

    /// <summary>Rule 3: the image named like the .cue, or else the only image of a package of one game.</summary>
    private static List<int>? ByCueName(string cueStem, bool packGuess, IReadOnlyList<CueCandidate> files)
    {
        var images = Indexes(files, f => IsImage(f.Name));
        var named = images.Where(i => Path.GetFileNameWithoutExtension(files[i].Name)
            .Equals(cueStem, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Count == 1) return named;
        if (named.Count == 0 && packGuess && images.Count == 1) return images;
        return null;
    }

    /// <summary>
    /// Rule 4: each FILE takes the only image whose "(Track N)" is the number of its first track. The names must start
    /// like the .cue, always.
    /// </summary>
    private static List<int>? ByTrack(CueSheet sheet, string cueStem, IReadOnlyList<CueCandidate> files)
    {
        var tagged = new List<(int Index, int Track, string Start)>();
        for (var i = 0; i < files.Count; i++)
        {
            if (!IsImage(files[i].Name)) continue;
            var stem = Path.GetFileNameWithoutExtension(files[i].Name);
            var m = TrackTag().Match(stem);
            if (!m.Success || !int.TryParse(m.Groups["n"].Value, out var n)) continue;
            var start = stem[..m.Index].Trim();
            if (start.Equals(cueStem, StringComparison.OrdinalIgnoreCase)) tagged.Add((i, n, start));
        }

        var result = new List<int>(sheet.Files.Count);
        string? start0 = null;
        for (var f = 0; f < sheet.Files.Count; f++)
        {
            var first = sheet.Tracks.FirstOrDefault(t => t.FileIndex == f);
            if (first is null) return null;
            var hits = tagged.Where(t => t.Track == first.Number).ToList();
            if (hits.Count != 1) return null;
            start0 ??= hits[0].Start;
            if (!hits[0].Start.Equals(start0, StringComparison.OrdinalIgnoreCase)) return null;
            result.Add(hits[0].Index);
        }
        return result;
    }

    /// <summary>Whole sectors, not empty, and every position (INDEX) of the sheet inside its file.</summary>
    private static bool Fits(CueSheet sheet, IReadOnlyList<long> sizes)
    {
        if (sizes.Any(s => s <= 0 || s % VcdHeader.SectorSize != 0)) return false;
        return sheet.Tracks.All(t =>
        {
            var sectors = sizes[t.FileIndex] / VcdHeader.SectorSize;
            return t.Index0Sectors < sectors && t.Index1Sectors < sectors;
        });
    }

    internal static bool IsImage(string name)
    {
        var ext = Path.GetExtension(name);
        return ext.Equals(".bin", StringComparison.OrdinalIgnoreCase) || ext.Equals(".img", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The name after the last slash of either kind, whatever computer wrote it.</summary>
    internal static string LastName(string name)
    {
        var cut = name.LastIndexOfAny(['/', '\\']);
        return cut < 0 ? name : name[(cut + 1)..];
    }

    private static List<int> Indexes(IReadOnlyList<CueCandidate> files, Func<CueCandidate, bool> match)
    {
        var list = new List<int>();
        for (var i = 0; i < files.Count; i++)
            if (match(files[i])) list.Add(i);
        return list;
    }

    private static bool Distinct(List<int> picked) => picked.Distinct().Count() == picked.Count;
}
