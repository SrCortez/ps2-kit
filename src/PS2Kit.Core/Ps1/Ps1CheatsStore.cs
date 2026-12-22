using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Ps1;

/// <summary>What the "Configurar jogo de PS1" window opens with: the file of disc 1.</summary>
/// <param name="OptionsDiffer">The options of the screen are not the same on every disc; saving a change makes them so.</param>
/// <param name="LinesDiffer">The other lines are not the same on every disc; the free field shows and changes disc 1's.</param>
/// <param name="HasGlobal">There is a POPS\CHEATS.TXT, which counts for every game.</param>
public sealed record Ps1Config(Ps1Settings Settings, bool OptionsDiffer, bool LinesDiffer, bool HasGlobal);

/// <summary>
/// The <c>CHEATS.TXT</c> of a PS1 game on the stick: one in the folder of each disc, <c>POPS\&lt;VCD name&gt;\</c>,
/// because each disc reads its own. The options of the screen go to the file of every disc, edited in place; each disc
/// keeps its own other lines (the free field changes them on every disc only when they are alike on all). The first
/// file stays as <c>CHEATS.TXT.bak</c>, made only when there is none yet; the file goes through a <c>.part</c>.
/// <c>POPS\CHEATS.TXT</c>, which counts for every game, is never written.
/// </summary>
public static partial class Ps1CheatsStore
{
    internal const string FileName = "CHEATS.TXT";
    private static string ReadFailedText => Texts.Ps1CheatsStore_ReadFailedText;
    private static string WriteFailedText => Texts.Ps1CheatsStore_WriteFailedText;
    internal static string TooBigText => Texts.Ps1CheatsStore_TooBigText;
    internal static string UnknownTextText => Texts.Ps1CheatsStore_UnknownTextText;
    internal static string BackupFailedText => Texts.Ps1CheatsStore_BackupFailedText;
    internal static string OneDiscFailedText => Texts.Ps1CheatsStore_OneDiscFailedText;
    internal static string SomeDiscsFailedText => Texts.Ps1CheatsStore_SomeDiscsFailedText;

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    [GeneratedRegex(@"^D(?<n>\d+)_", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiscPrefix();

    /// <summary>The folder and file of one disc, and its number as the VCD name says ("D2_…"; 1 for one disc).</summary>
    internal sealed record Disc(int Number, string Folder, string File);

    /// <summary>A file as read: its bytes, its text, and how to write it back (encoding and mark).</summary>
    internal sealed record Read(byte[] Bytes, string Text, Encoding Encoding, byte[] Mark);

    /// <summary>Throws <see cref="StickEditException"/> with a message ready to show.</summary>
    public static Ps1Config Load(string root, InstalledGame game)
    {
        RequireStick(root);
        var discs = Discs(root, game);
        var files = ReadAll(root, discs);
        var parsed = discs.Select(d => files[d] is { } f ? Ps1CheatsFile.Parse(f.Text) : Ps1Settings.Empty).ToList();
        var first = parsed[0];
        var optionsDiffer = parsed.Skip(1).Any(p => p with { Other = "" } != first with { Other = "" });
        var linesDiffer = parsed.Skip(1).Any(p => p.Other != first.Other);
        bool hasGlobal;
        try { hasGlobal = File.Exists(Path.Combine(root, "POPS", FileName)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { hasGlobal = false; }
        return new Ps1Config(first, optionsDiffer, linesDiffer, hasGlobal);
    }

    /// <summary>
    /// Applies the options to the file of every disc (or deletes it when nothing is left). The free field goes to every
    /// disc when their other lines are all alike, else only to disc 1. A <c>.bak</c> is made of each file that changes,
    /// only when there is none yet; if one cannot be made, the ones made in this try are taken back and nothing changes.
    /// A disc that then fails is named.
    /// </summary>
    public static void Save(string root, InstalledGame game, Ps1Settings settings)
    {
        RequireStick(root);
        if (Ps1CheatsFile.Problem(settings) is { } problem) throw new StickEditException(problem);
        var discs = Discs(root, game);
        var files = ReadAll(root, discs);
        var others = discs.Select(d => files[d] is { } f ? Ps1CheatsFile.Parse(f.Text).Other : "").ToList();
        var linesAlike = others.All(o => o == others[0]);

        var changing = new List<(Disc Disc, byte[]? Bytes)>();
        for (var i = 0; i < discs.Count; i++)
        {
            var old = files[discs[i]];
            var mine = settings with { Other = linesAlike || i == 0 ? settings.Other : others[i] };
            var text = Ps1CheatsFile.Edit(old?.Text, mine);
            var bytes = text.Length == 0 ? null : Encode(text, old);
            var same = old is null ? bytes is null : bytes is not null && old.Bytes.AsSpan().SequenceEqual(bytes);
            if (!same) changing.Add((discs[i], bytes));
        }
        if (changing.Count == 0) return;

        var made = new List<string>();
        foreach (var (d, _) in changing)
        {
            if (files[d] is not { } old) continue;
            var bak = d.File + ".bak";
            try
            {
                if (File.Exists(bak)) continue;   // it keeps the first file
                WriteAtomic(bak, old.Bytes);
                made.Add(bak);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                foreach (var m in made)
                {
                    try { File.Delete(m); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
                }
                throw new StickEditException(Directory.Exists(root) ? BackupFailedText : StickGameEdits.StickMissingText, e);
            }
        }

        var failed = new List<int>();
        Exception? last = null;
        foreach (var (d, bytes) in changing)
        {
            try
            {
                if (bytes is null) File.Delete(d.File);
                else WriteAtomic(d.File, bytes);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add(d.Number);
                last = e;
            }
        }
        if (failed.Count == 0) return;
        if (!Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText, last);
        // Nothing written at all is no "gravei": the same text as any other failed write.
        if (failed.Count == changing.Count) throw new StickEditException(WriteFailedText, last);
        throw new StickEditException(failed.Count == 1
            ? string.Format(CultureInfo.InvariantCulture, OneDiscFailedText, failed[0])
            : string.Format(CultureInfo.InvariantCulture, SomeDiscsFailedText, Numbers(failed)), last);
    }

    /// <summary>True when the folder of any disc of the game has a <c>CHEATS.TXT</c> (the Config column).</summary>
    internal static bool HasFile(string root, IEnumerable<string> vcdPaths)
    {
        try
        {
            return vcdPaths.Any(v => Path.GetFileNameWithoutExtension(v).Trim().Length > 0 &&
                                     File.Exists(Path.Combine(root, "POPS", Path.GetFileNameWithoutExtension(v), FileName)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The discs on the stick now; each path is checked to be in a game folder of <c>POPS</c>, never <c>POPS</c> itself.</summary>
    internal static List<Disc> Discs(string root, InstalledGame game)
    {
        var vcds = Ps1OnStick.DiscPaths(root, game);
        if (vcds.Count == 0) throw new StickEditException(StickGameEdits.MissingGameText);
        var pops = Path.GetFullPath(Path.Combine(root, "POPS"));
        var list = new List<Disc>(vcds.Count);
        foreach (var vcd in vcds)
        {
            var stem = Path.GetFileNameWithoutExtension(vcd);
            var folder = stem.Trim().Length == 0 ? null : StickGameEdits.Inside(root, Path.Combine(pops, stem));
            if (folder is null || !string.Equals(Path.GetDirectoryName(folder), pops, StringComparison.OrdinalIgnoreCase))
                throw new StickEditException(StickGameEdits.MissingGameText);
            var m = DiscPrefix().Match(stem);
            var number = m.Success && int.TryParse(m.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 1;
            list.Add(new Disc(number, folder, Path.Combine(folder, FileName)));
        }
        return list;
    }

    /// <summary>The file of every disc (null when there is none); one too big or not understood refuses them all.</summary>
    internal static Dictionary<Disc, Read?> ReadAll(string root, List<Disc> discs)
    {
        try
        {
            var all = new Dictionary<Disc, Read?>();
            foreach (var d in discs)
            {
                var info = new FileInfo(d.File);
                if (!info.Exists) { all[d] = null; continue; }
                var where = Path.Combine("POPS", Path.GetFileName(d.Folder));
                if (info.Length > Ps1CheatsFile.MaxBytes)
                    throw new StickEditException(string.Format(CultureInfo.InvariantCulture, TooBigText, where));
                all[d] = Decode(File.ReadAllBytes(d.File))
                         ?? throw new StickEditException(string.Format(CultureInfo.InvariantCulture, UnknownTextText, where));
            }
            return all;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(Directory.Exists(root) ? ReadFailedText : StickGameEdits.StickMissingText, e);
        }
    }

    /// <summary>
    /// UTF-16 with its mark (either order); UTF-8 when the bytes are valid UTF-8 (with or without a BOM); Latin-1
    /// otherwise. Null when the bytes hold a zero (UTF-16 without its mark, UTF-32, or not a text): it is not touched.
    /// </summary>
    internal static Read? Decode(byte[] bytes)
    {
        var span = bytes.AsSpan();
        if (span.StartsWith((byte[])[0xFF, 0xFE, 0, 0])) return null;
        if (span.StartsWith((byte[])[0xFF, 0xFE])) return Utf16(bytes, new UnicodeEncoding(false, false, true));
        if (span.StartsWith((byte[])[0xFE, 0xFF])) return Utf16(bytes, new UnicodeEncoding(true, false, true));
        if (span.Contains((byte)0)) return null;
        var bom = span.StartsWith(Bom);
        try { return new Read(bytes, StrictUtf8.GetString(bom ? bytes[3..] : bytes), Utf8NoBom, bom ? Bom : []); }
        catch (DecoderFallbackException) { return new Read(bytes, Encoding.Latin1.GetString(bytes), Encoding.Latin1, []); }
    }

    private static Read? Utf16(byte[] bytes, Encoding encoding)
    {
        if (bytes.Length % 2 != 0) return null;
        try { return new Read(bytes, encoding.GetString(bytes, 2, bytes.Length - 2), encoding, bytes[..2]); }
        catch (DecoderFallbackException) { return null; }
    }

    /// <summary>
    /// A new file is UTF-8 without a BOM. An existing one keeps its encoding and its mark; Latin-1 becomes UTF-8 only
    /// when the new text has a letter Latin-1 does not hold. The line ends come with the text.
    /// </summary>
    internal static byte[] Encode(string text, Read? old)
    {
        if (old is null) return Utf8NoBom.GetBytes(text);
        if (old.Encoding == Encoding.Latin1 && text.Any(c => c > 'ÿ')) return Utf8NoBom.GetBytes(text);
        return [.. old.Mark, .. old.Encoding.GetBytes(text)];
    }

    private static string Numbers(List<int> n) =>
        n.Count == 1 ? n[0].ToString(CultureInfo.InvariantCulture)
        : string.Join(", ", n.Take(n.Count - 1)) + " e " + n[^1].ToString(CultureInfo.InvariantCulture);

    internal static void RequireStick(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new StickEditException(StickGameEdits.StickMissingText);
    }

    /// <summary>
    /// Writes through <c>&lt;path&gt;.part</c>, moved over the file at the end. With <paramref name="readBack"/>, the part is
    /// read again and compared before the move (a difference is an <see cref="IOException"/>). With
    /// <paramref name="overwrite"/> false, a file already there stops it.
    /// </summary>
    /// <param name="makeFolder">False: the folder must already be there (a stick taken out is never made again on the computer).</param>
    internal static void WriteAtomic(string path, byte[] bytes, Func<string, byte[]>? readBack = null, bool overwrite = true, bool makeFolder = true)
    {
        if (makeFolder) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            File.WriteAllBytes(part, bytes);
            if (readBack is not null && !readBack(part).AsSpan().SequenceEqual(bytes)) throw new IOException();
            File.Move(part, path, overwrite);
        }
        catch
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
