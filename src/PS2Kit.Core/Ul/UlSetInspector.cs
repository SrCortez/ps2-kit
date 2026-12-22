using System.Text;
using PS2Kit.Core.Games;
using PS2Kit.Core.Iso;

namespace PS2Kit.Core.Ul;

/// <summary>Why a set of parts is not a whole game.</summary>
public enum UlSetProblem { None, MissingParts, WrongSize, TooMany, MissingEnd, Unreadable }

/// <summary>What the parts of one game hold.</summary>
/// <param name="Problem">Not <see cref="UlSetProblem.None"/>: the set is not a whole game and must never enter the list.</param>
/// <param name="Text">The pt-BR reason, which says what to do; null when there is no problem.</param>
/// <param name="DiscCode">The code of the disc read through ISO9660; null when it could not be read.</param>
/// <param name="Media">By the total size, as in the rest of the program.</param>
public sealed record UlSetInspection(UlPartSet Set, UlSetProblem Problem, string? Text, GameCode? DiscCode, DiscMedia Media);

/// <summary>Checks that a set of parts is a whole PS2 game. Reads only.</summary>
public static class UlSetInspector
{
    public const int MaxParts = 255;

    public static string TooManyText => Texts.UlSetInspector_TooManyText;
    public static string MissingEndText => Texts.UlSetInspector_MissingEndText;
    public static string UnreadableText => Texts.UlSetInspector_UnreadableText;

    public static UlSetInspection Inspect(UlPartSet set, UlLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(set);
        var l = limits ?? new UlLimits();
        var media = set.TotalBytes <= l.CdMaxBytes ? DiscMedia.CD : DiscMedia.DVD;
        UlSetInspection Fail(UlSetProblem p, string text) => new(set, p, text, null, media);

        var parts = set.Parts;
        if (parts.Count == 0) return Fail(UlSetProblem.MissingParts, MissingText([0]));
        if (parts.Count > MaxParts || parts[^1].Index >= MaxParts) return Fail(UlSetProblem.TooMany, TooManyText);

        // Numbering: 0 to n-1 with no gap (a repeated number counts as a gap: the set is not what a copy writes).
        var present = parts.Select(p => p.Index).ToHashSet();
        var missing = Enumerable.Range(0, parts[^1].Index + 1).Where(i => !present.Contains(i)).ToList();
        if (missing.Count > 0) return Fail(UlSetProblem.MissingParts, MissingText(missing));
        if (present.Count != parts.Count)
        {
            var repeated = parts.GroupBy(p => p.Index).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            return Fail(UlSetProblem.WrongSize, WrongSizeText(repeated));
        }

        // Sizes: every part but the last is whole; the last has 1 byte to one whole part.
        var wrong = new List<int>();
        for (int i = 0; i < parts.Count; i++)
        {
            var last = i == parts.Count - 1;
            var len = parts[i].Length;
            if (last ? len <= 0 || len > l.PartBytes : len != l.PartBytes) wrong.Add(parts[i].Index);
        }
        if (wrong.Count > 0) return Fail(UlSetProblem.WrongSize, WrongSizeText(wrong));

        // Only now the disc. The declared size comes before SYSTEM.CNF: without the last part, SYSTEM.CNF may be in it.
        var stream = new UlPartsStream(parts);
        Iso9660Reader reader;
        try { reader = Iso9660Reader.Open(stream); }
        catch (Exception e) when (IsUnreadable(e))
        {
            stream.Dispose();
            return Fail(UlSetProblem.Unreadable, UnreadableText);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
        using (reader)
        {
            // Bigger than the parts with the last one short: maybe a trimmed ISO, accepted as it is.
            if (reader.VolumeSizeBytes > set.TotalBytes && parts[^1].Length == l.PartBytes) return Fail(UlSetProblem.MissingEnd, MissingEndText);
            try
            {
                var cnf = reader.ReadRootFile("SYSTEM.CNF", Iso9660Reader.MaxSystemCnfBytes);
                var code = cnf is null ? null : SystemCnf.ParseBoot2(Encoding.Latin1.GetString(cnf));
                if (code is null) return Fail(UlSetProblem.Unreadable, UnreadableText);
                return new UlSetInspection(set, UlSetProblem.None, null, code, media);
            }
            catch (Exception e) when (IsUnreadable(e))
            {
                return Fail(UlSetProblem.Unreadable, UnreadableText);
            }
        }
    }

    private static bool IsUnreadable(Exception e) =>
        e is InvalidIsoException or IOException or InvalidDataException or UnauthorizedAccessException;

    /// <summary>"1, 2 e 4": part numbers as people count them (from 1).</summary>
    public static string PartList(IEnumerable<int> zeroBased)
    {
        var n = zeroBased.Select(i => (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
        return n.Count <= 1 ? string.Concat(n) : string.Join(", ", n.Take(n.Count - 1)) + " e " + n[^1];
    }

    private static string MissingText(IReadOnlyList<int> missing) =>
        TextFormat.With(Texts.UlSetInspector_MissingText, PartList(missing));

    private static string WrongSizeText(IReadOnlyList<int> wrong) =>
        TextFormat.With(Texts.UlSetInspector_WrongSizeText, PartList(wrong));
}
