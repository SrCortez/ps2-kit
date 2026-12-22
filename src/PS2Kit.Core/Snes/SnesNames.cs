using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Snes;

/// <summary>
/// The names a Super Nintendo game gets on the stick: the title shown by OPL, the <c>APPS</c> folder, the emulator copy
/// (<c>SN_&lt;NAME&gt;.ELF</c>, also the key of its cover) and the ROM in <c>SNES\</c> with the <c>argv1</c> that points at it.
/// Limits of OPL (<c>include/appsupport.h</c>): title up to 128 characters, boot up to 64, argv1 up to 128.
/// </summary>
public static partial class SnesNames
{
    /// <summary>The folder of the ROMs in the root of the stick.</summary>
    public const string RomFolder = "SNES";

    /// <summary>
    /// The start of <c>argv1</c>: how the emulator reaches <see cref="RomFolder"/> on the PS2. The one place to change after the
    /// test on the console (<c>mass:</c> or <c>mass0:</c>). <b>Not confirmed on a PS2.</b>
    /// </summary>
    public const string ArgvPrefix = "mass:/" + RomFolder + "/";

    /// <summary>
    /// The ROM on the stick gets a name of letters, digits and <c>_</c> only, so spaces, accents and brackets never reach
    /// <c>argv1</c> (whether they pass is <b>not confirmed on a PS2</b>). The pretty name stays in <c>title=</c>.
    /// </summary>
    public static readonly bool SafeRomNames = true;

    /// <summary>The start of every game folder in <c>APPS</c>: groups them in OPL and lets the program know its own.</summary>
    public const string FolderPrefix = "SNES - ";

    public const string ElfPrefix = "SN_";
    public const int TitleMax = 128;
    public const int ElfMax = 64;
    public const int ArgvMax = 128;
    public const int FolderMax = 64;

    /// <summary>Letters of the ELF name besides <c>SN_</c>, the counter and <c>.ELF</c>: short, so the name reads well on a PS2 screen.</summary>
    private const int ElfStemMax = 40;

    /// <summary>Letters of the ROM name before its counter and extension.</summary>
    private const int RomStemMax = 48;

    private static readonly string[] RomExtensions = [".sfc", ".smc", ".fig", ".swc", ".bin"];

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Marks();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^SN_[A-Z0-9_]{1,52}\.ELF$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OurElf();

    [GeneratedRegex(@"^[A-Za-z0-9_]{1,60}\.(sfc|smc|fig|swc|bin)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OurRom();

    [GeneratedRegex(@"^[IVX]+$")]
    private static partial Regex Roman();

    /// <summary>True for an ELF name this program writes (<c>SN_</c>, capitals, digits and <c>_</c>).</summary>
    public static bool IsOurElfName(string name) => OurElf().IsMatch(name);

    /// <summary>True for a ROM name this program writes (letters, digits and <c>_</c>, a cartridge extension).</summary>
    public static bool IsOurRomName(string name) => OurRom().IsMatch(name);

    /// <summary>
    /// The name proposed for OPL: the file name without the marks in brackets (<c>(USA)</c>, <c>[!]</c>), unless it looks like a
    /// code (one word of up to 8 letters, like <c>ct</c> or <c>smw</c>) and the cartridge has a readable title, which then goes
    /// in Title Case.
    /// </summary>
    public static string SuggestTitle(SnesRomInfo rom)
    {
        var stem = Path.GetFileNameWithoutExtension(rom.EntryInZip ?? rom.FileName);
        var plain = CleanTitle(Marks().Replace(stem, " ").Replace('_', ' '));
        var looksLikeName = plain.Length > 8 || plain.Contains(' ');
        if ((looksLikeName || rom.HeaderTitle is null) && plain.Length > 0) return plain;
        return rom.HeaderTitle is { } header ? CleanTitle(TitleCase(header)) : plain;
    }

    /// <summary>No line breaks or control characters, single spaces, at most <see cref="TitleMax"/> characters.</summary>
    public static string CleanTitle(string title)
    {
        var sb = new StringBuilder(title.Length);
        foreach (var c in title) sb.Append(char.IsControl(c) ? ' ' : c);
        var text = Spaces().Replace(sb.ToString(), " ").Trim();
        return text.Length > TitleMax ? text[..TitleMax].TrimEnd() : text;
    }

    private static string TitleCase(string header)
    {
        var words = header.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var upper = words[i].ToUpperInvariant();
            words[i] = Roman().IsMatch(upper) && upper.Length > 1 ? upper : char.ToUpperInvariant(words[i][0]) + words[i][1..];
        }
        return string.Join(' ', words);
    }

    /// <summary><c>SN_&lt;NAME&gt;.ELF</c>: capitals, digits and <c>_</c>, up to 64 characters, different from every name in <paramref name="taken"/>.</summary>
    public static string ElfName(string title, ISet<string> taken)
    {
        var stem = Ascii(title).ToUpperInvariant();
        if (stem.Length == 0) stem = "JOGO";
        if (stem.Length > ElfStemMax) stem = stem[..ElfStemMax].TrimEnd('_');
        for (var n = 1; ; n++)
        {
            var name = ElfPrefix + stem + (n == 1 ? "" : "_" + n.ToString(CultureInfo.InvariantCulture)) + ".ELF";
            if (!taken.Contains(name)) return name;
        }
    }

    /// <summary><c>SNES - &lt;title&gt;</c> without the characters FAT and exFAT refuse, up to <see cref="FolderMax"/> characters.</summary>
    public static string FolderName(string title)
    {
        var sb = new StringBuilder();
        foreach (var c in CleanTitle(title))
        {
            if (c == ':') sb.Append(" -");
            else if (c is '/' or '\\') sb.Append(' ');
            else if (c is '?' or '*' or '"' or '<' or '>' or '|') continue;
            else sb.Append(c);
        }
        var name = Spaces().Replace(sb.ToString(), " ").Trim().TrimEnd('.', ' ').TrimStart('.', ' ');
        if (name.Length == 0) name = "Jogo";
        var full = FolderPrefix + name;
        return full.Length > FolderMax ? full[..FolderMax].TrimEnd('.', ' ') : full;
    }

    /// <summary>
    /// The name of the ROM in <c>SNES\</c>: the file name made of letters, digits and <c>_</c> (accents taken off), its own
    /// extension in lower case (<c>.sfc</c> for a patched copy, which never has a copier header), different from every name in
    /// <paramref name="taken"/>. A patched copy gets <c>_traduzido</c>, so it never takes the place of the plain one.
    /// </summary>
    public static string RomFileName(SnesRomInfo rom, ISet<string> taken, bool patched = false)
    {
        var source = rom.EntryInZip ?? rom.FileName;
        var ext = patched ? ".sfc" : Path.GetExtension(source).ToLowerInvariant();
        if (!RomExtensions.Contains(ext)) ext = ".sfc";
        var stem = Ascii(Marks().Replace(Path.GetFileNameWithoutExtension(source), m => " " + m.Value[1..^1] + " "));
        if (stem.Length == 0) stem = "jogo";
        if (stem.Length > RomStemMax) stem = stem[..RomStemMax].TrimEnd('_');
        if (patched) stem += "_traduzido";
        for (var n = 1; ; n++)
        {
            var name = stem + (n == 1 ? "" : "_" + n.ToString(CultureInfo.InvariantCulture)) + ext;
            if (!taken.Contains(name)) return name;
        }
    }

    /// <summary>The <c>argv1=</c> of the game: <see cref="ArgvPrefix"/> and the ROM name. Throws when it passes 128 characters.</summary>
    public static string Argv1(string romFileName)
    {
        var argv = ArgvPrefix + romFileName;
        if (argv.Length > ArgvMax) throw new ArgumentException(Texts.SnesNames_ArgvTooLong, nameof(romFileName));
        return argv;
    }

    /// <summary>Letters and digits without accents; every other run of characters becomes one <c>_</c>, none at the ends.</summary>
    private static string Ascii(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        return sb.ToString().Trim('_');
    }
}
