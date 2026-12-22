using System.Text;

namespace PS2Kit.Core.Ps1;

/// <summary>The modes of which POPStarter takes only one (the number is the one in the command).</summary>
public enum Ps1SoundMode { None = 0, Mode1 = 1, Mode2 = 2, Mode3 = 3, Mode5 = 5 }

/// <summary>What the "Configurar jogo de PS1" screen shows of a <c>CHEATS.TXT</c>.</summary>
/// <param name="Sound">Null when the file has more than one: the person must choose.</param>
/// <param name="Other">Every other line, as it is, in order, joined with "\n".</param>
public sealed record Ps1Settings(Ps1SoundMode? Sound, bool FixImage, bool FixStart, bool HdTvFix, bool Smooth, string Other)
{
    public static readonly Ps1Settings Empty = new(Ps1SoundMode.None, false, false, false, false, "");
}

/// <summary>
/// Reads and edits the <c>CHEATS.TXT</c> of a POPStarter game folder (the POPStarter wiki, pages <c>cheat-engine</c>,
/// <c>special-cheats</c> and <c>compatibility</c>, 2017 copies; see <c>docs/formato-cheats-popstarter.md</c>). Only the
/// commands of the screen are understood; a command is the first word of its line, in any case. The file is edited in
/// place: a line whose meaning does not change comes out byte for byte the same (spaces, case, comments, line ends);
/// an option turned off takes only its line away; an option turned on goes in one fixed place, right after the first
/// <c>$SAFEMODE</c> (or at the top, after a new <c>$SAFEMODE</c>). The end of the file, with or without a line break,
/// is kept.
/// </summary>
public static class Ps1CheatsFile
{
    public const int MaxBytes = 64 * 1024;

    private const string SafeMode = "$SAFEMODE";
    private const string FixImageCommand = "$COMPATIBILITY_0x04";
    private const string FixStartCommand = "$COMPATIBILITY_0x06";
    private const string HdTvFixCommand = "$HDTVFIX";
    private const string SmoothCommand = "$SMOOTH";

    private static string TwoModesText => Texts.Ps1CheatsFile_TwoModesText;
    private static string TypedModeText => Texts.Ps1CheatsFile_TypedModeText;

    private static readonly (Ps1SoundMode Mode, string Command)[] SoundCommands =
    [
        (Ps1SoundMode.Mode1, "$COMPATIBILITY_0x01"),
        (Ps1SoundMode.Mode2, "$COMPATIBILITY_0x02"),
        (Ps1SoundMode.Mode3, "$COMPATIBILITY_0x03"),
        (Ps1SoundMode.Mode5, "$COMPATIBILITY_0x05"),
    ];

    /// <summary>Every command of the screen, in the fixed order in which new ones are written.</summary>
    private static readonly string[] ScreenCommands =
        [.. SoundCommands.Select(c => c.Command), FixImageCommand, FixStartCommand, HdTvFixCommand, SmoothCommand];

    /// <summary>One line of the file and the line break after it ("\r\n", "\n", or "" for the last one without).</summary>
    private sealed record Line(string Text, string End);

    public static Ps1Settings Parse(string text)
    {
        var sounds = new HashSet<Ps1SoundMode>();
        bool fixImage = false, fixStart = false, hdTv = false, smooth = false;
        var other = new List<string>();
        foreach (var line in Split(text))
        {
            var command = ScreenCommandOf(line.Text);
            if (IsSafeMode(line.Text)) continue;   // kept where it is, never shown
            if (command is null) other.Add(line.Text);
            else if (SoundOf(command) is { } mode) sounds.Add(mode);
            else if (command == FixImageCommand) fixImage = true;
            else if (command == FixStartCommand) fixStart = true;
            else if (command == HdTvFixCommand) hdTv = true;
            else smooth = true;
        }
        Ps1SoundMode? sound = sounds.Count switch { 0 => Ps1SoundMode.None, 1 => sounds.First(), _ => null };
        return new Ps1Settings(sound, fixImage, fixStart, hdTv, smooth, string.Join("\n", other));
    }

    /// <summary>A new file (Windows line ends); "" when there is nothing to write.</summary>
    public static string Build(Ps1Settings s) => Edit(null, s);

    /// <summary>
    /// <paramref name="original"/> with the settings applied in place (null or "" for a new file); "" when nothing is left
    /// (no option and no line with text: the file should go). The settings must have no <see cref="Problem"/>.
    /// </summary>
    public static string Edit(string? original, Ps1Settings s) => Edit(original, s, addSafeMode: false);

    /// <summary>
    /// Same, and with <paramref name="addSafeMode"/> a <c>$SAFEMODE</c> also goes in when the file has no SAFEMODE line at
    /// all (on or off) even if no option is added, and a file with nothing but it is kept (stage 16: the pack asks for it).
    /// </summary>
    internal static string Edit(string? original, Ps1Settings s, bool addSafeMode)
    {
        var lines = Split(original ?? "");
        var isNew = lines.Count == 0;
        var nl = original is not null && original.Contains('\n') && !original.Contains("\r\n", StringComparison.Ordinal) ? "\n" : "\r\n";
        var finalBreak = isNew || lines[^1].End.Length > 0;

        var free = lines.Where(l => IsFree(l.Text)).ToList();
        if (s.Other != string.Join("\n", free.Select(l => l.Text)))
            lines = WithFree(lines, free, s.Other.Length == 0 ? [] : s.Other.Split('\n').Select(t => t.TrimEnd('\r')).ToList(), nl);

        var wanted = Wanted(s);
        lines = lines.Where(l => ScreenCommandOf(l.Text) is not { } c || wanted.Contains(c)).ToList();
        var present = lines.Select(l => ScreenCommandOf(l.Text)).OfType<string>().ToHashSet();
        var adding = wanted.Where(c => !present.Contains(c)).Select(c => new Line(c, nl)).ToList();

        var hasSafe = lines.Any(l => IsSafeMode(l.Text));
        var safeOff = lines.Any(l => IsFree(l.Text) && Is(FirstWord(l.Text), SafeMode[1..]));
        if (adding.Count > 0 || isNew || (addSafeMode && !hasSafe && !safeOff))
        {
            var at = hasSafe ? lines.FindIndex(l => IsSafeMode(l.Text)) + 1 : 0;
            if (!hasSafe && !safeOff) adding.Insert(0, new Line(SafeMode, nl));
            lines.InsertRange(at, adding);
        }

        // A file with $SAFEMODE alone goes only when the pack asks for it: it is what the pack itself brings for most games.
        if (!lines.Any(l => ScreenCommandOf(l.Text) is not null || (IsFree(l.Text) && l.Text.Trim().Length > 0))
            && !(addSafeMode && lines.Any(l => IsSafeMode(l.Text)))) return "";

        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            var end = lines[i].End;
            if (i < lines.Count - 1 || finalBreak) { if (end.Length == 0) end = nl; }
            else end = "";
            sb.Append(lines[i].Text).Append(end);
        }
        return sb.ToString();
    }

    /// <summary>
    /// The free lines replaced by <paramref name="newFree"/>. A line found in both (the longest common sequence) stays as
    /// it was, line break included; every other line of the file (commands of the screen, $SAFEMODE) stays right after
    /// the same free line it followed.
    /// </summary>
    private static List<Line> WithFree(List<Line> lines, List<Line> oldFree, List<string> newFree, string nl)
    {
        var toNew = Match(oldFree.Select(l => l.Text).ToList(), newFree);
        var fromOld = new int[newFree.Count];
        Array.Fill(fromOld, -1);
        for (var i = 0; i < toNew.Length; i++)
            if (toNew[i] >= 0) fromOld[toNew[i]] = i;

        // Where each other line goes: right after the new place of the last kept free line before it.
        var anchored = new List<(int Anchor, Line Line)>();
        var seen = 0;
        var anchor = 0;
        foreach (var l in lines)
        {
            if (IsFree(l.Text))
            {
                if (toNew[seen] >= 0) anchor = toNew[seen] + 1;
                seen++;
                continue;
            }
            anchored.Add((anchor, l));
        }

        var result = new List<Line>();
        for (var j = 0; j <= newFree.Count; j++)
        {
            result.AddRange(anchored.Where(x => x.Anchor == j).Select(x => x.Line));
            if (j < newFree.Count) result.Add(fromOld[j] >= 0 ? oldFree[fromOld[j]] : new Line(newFree[j], nl));
        }
        return result;
    }

    /// <summary>
    /// For each old line, the index of the same line in the new list, or -1: the lines alike at the start and at the
    /// end, then the longest common sequence of the middle (skipped when the middle is very large: then nothing in it
    /// matches, and the other lines go before it).
    /// </summary>
    private static int[] Match(List<string> old, List<string> neu)
    {
        var map = new int[old.Count];
        Array.Fill(map, -1);
        int p = 0;
        while (p < old.Count && p < neu.Count && old[p] == neu[p]) { map[p] = p; p++; }
        int q = 0;
        while (q < old.Count - p && q < neu.Count - p && old[^(q + 1)] == neu[^(q + 1)])
        {
            map[old.Count - 1 - q] = neu.Count - 1 - q;
            q++;
        }
        int n = old.Count - p - q, m = neu.Count - p - q;
        if (n == 0 || m == 0 || (long)n * m > 4_000_000) return map;

        var len = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                len[i, j] = old[p + i] == neu[p + j] ? len[i + 1, j + 1] + 1 : Math.Max(len[i + 1, j], len[i, j + 1]);
        for (int i = 0, j = 0; i < n && j < m;)
        {
            if (old[p + i] == neu[p + j]) { map[p + i] = p + j; i++; j++; }
            else if (len[i + 1, j] >= len[i, j + 1]) i++;
            else j++;
        }
        return map;
    }

    /// <summary>The commands the settings ask for, in the fixed order.</summary>
    private static HashSet<string> Wanted(Ps1Settings s)
    {
        var set = new HashSet<string>();
        if (SoundCommands.FirstOrDefault(c => c.Mode == s.Sound).Command is { } sound) set.Add(sound);
        if (s.FixImage) set.Add(FixImageCommand);
        if (s.FixStart) set.Add(FixStartCommand);
        if (s.HdTvFix) set.Add(HdTvFixCommand);
        if (s.Smooth) set.Add(SmoothCommand);
        return ScreenCommands.Where(set.Contains).ToHashSet();
    }

    /// <summary>Null when it can be saved; otherwise what to tell the user (pt-BR).</summary>
    public static string? Problem(Ps1Settings s)
    {
        if (s.Sound is null) return TwoModesText;
        foreach (var line in Split(s.Other))
        {
            if (ScreenCommandOf(line.Text) is not null) return string.Format(TypedModeText, FirstWord(line.Text));
        }
        return null;
    }

    /// <summary>Lines of <see cref="Ps1Settings.Other"/> that are not a command, a comment or blank.</summary>
    public static int IdleLines(string other) => Split(other).Count(line =>
    {
        var t = line.Text.Trim();
        return t.Length > 0 && !t.StartsWith('$') && !t.StartsWith("//", StringComparison.Ordinal) && !t.StartsWith('#');
    });

    /// <summary>The command of a sound mode ("$COMPATIBILITY_0x01"); null for none.</summary>
    internal static string? SoundCommand(Ps1SoundMode mode) => SoundCommands.FirstOrDefault(c => c.Mode == mode).Command;

    /// <summary>The text has a SAFEMODE line: on (<c>$SAFEMODE</c>) when <paramref name="on"/>, or on or off (without the <c>$</c>).</summary>
    internal static bool HasSafeMode(string text, bool on) =>
        Split(text).Any(l => IsSafeMode(l.Text) || (!on && Is(FirstWord(l.Text), SafeMode[1..])));

    /// <summary>The lines of a text without their line breaks; a text ending in a break has no empty last line.</summary>
    internal static IReadOnlyList<string> Lines(string text) => Split(text).Select(l => l.Text).ToList();

    private static Ps1SoundMode? SoundOf(string command)
    {
        foreach (var (mode, c) in SoundCommands)
            if (c == command) return mode;
        return null;
    }

    /// <summary>The command of the screen on this line, in its standard spelling; null for any other line.</summary>
    private static string? ScreenCommandOf(string line)
    {
        var word = FirstWord(line);
        return ScreenCommands.FirstOrDefault(c => Is(word, c));
    }

    private static bool IsSafeMode(string line) => Is(FirstWord(line), SafeMode);

    private static bool IsFree(string line) => ScreenCommandOf(line) is null && !IsSafeMode(line);

    private static bool Is(string word, string command) => word.Equals(command, StringComparison.OrdinalIgnoreCase);

    private static string FirstWord(string line)
    {
        var t = line.Trim();
        var end = t.IndexOfAny([' ', '\t']);
        return end < 0 ? t : t[..end];
    }

    /// <summary>The lines of a text, each with its own line break; a text ending in a break has no empty last line.</summary>
    private static List<Line> Split(string text)
    {
        var list = new List<Line>();
        var i = 0;
        while (i < text.Length)
        {
            var n = text.IndexOf('\n', i);
            if (n < 0) { list.Add(new Line(text[i..], "")); break; }
            var end = n > i && text[n - 1] == '\r' ? n - 1 : n;
            list.Add(new Line(text[i..end], text[end..(n + 1)]));
            i = n + 1;
        }
        return list;
    }
}
