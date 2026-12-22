using System.Globalization;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Ps1;

/// <summary>Raised when a PS1 disc image cannot be understood. The message is shown to the user (pt-BR).</summary>
public sealed class Ps1FormatException(string message) : Exception(message);

/// <summary>One track of a CUE sheet. Sectors are relative to the start of its FILE.</summary>
public sealed record CueTrack(int Number, bool IsData, int FileIndex, long Index0Sectors, long Index1Sectors, string Mode = "");

/// <summary>A parsed CUE sheet. <see cref="Files"/> holds the FILE names as written in the CUE.</summary>
public sealed record CueSheet(IReadOnlyList<string> Files, IReadOnlyList<CueTrack> Tracks);

public static class CueParser
{
    private static readonly Regex FileLine = new(
        @"^FILE\s+(?:""(?<n>[^""]*)""|(?<n>\S+))\s+(?<t>\S+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TrackLine = new(
        @"^TRACK\s+(?<n>[0-9]+)\s+(?<t>\S+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IndexLine = new(
        @"^INDEX\s+(?<i>[0-9]+)\s+(?<m>[0-9]+):(?<s>[0-9]+):(?<f>[0-9]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A CD has at most 99 tracks; the table of the VCD header has room for exactly that many.</summary>
    public const int MaxTracks = 99;
    private const int MaxMinutes = 999;   // far above any CD (about 80), far below what would overflow

    private static Ps1FormatException Malformed(string what) =>
        new(TextFormat.With(Texts.CueSheet_Malformed, what));

    /// <summary>Digits already matched as ASCII; this only refuses a number outside <paramref name="min"/>..<paramref name="max"/> (or too long to be one).</summary>
    private static int Number(string digits, int min, int max, string what) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n
            : throw Malformed(what);
    private static readonly Regex GapLine = new(@"^(PREGAP|POSTGAP)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private sealed class Pending(int number, bool isData, int fileIndex, string mode)
    {
        public int Number { get; } = number;
        public bool IsData { get; } = isData;
        public int FileIndex { get; } = fileIndex;
        public string Mode { get; } = mode;
        public long? Index0 { get; set; }
        public long? Index1 { get; set; }
    }

    public static CueSheet Parse(string text)
    {
        var files = new List<string>();
        var pending = new List<Pending>();

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0) continue;

            if (GapLine.IsMatch(line))
                throw new Ps1FormatException(
                    Texts.CueSheet_Parse);

            var m = FileLine.Match(line);
            if (m.Success)
            {
                if (!m.Groups["t"].Value.Equals("BINARY", StringComparison.OrdinalIgnoreCase))
                    throw new Ps1FormatException(
                        Texts.CueSheet_Parse2);
                files.Add(m.Groups["n"].Value);
                continue;
            }

            m = TrackLine.Match(line);
            if (m.Success)
            {
                if (files.Count == 0)
                    throw new Ps1FormatException(Texts.CueSheet_Parse3);
                var isData = !m.Groups["t"].Value.Equals("AUDIO", StringComparison.OrdinalIgnoreCase);
                var number = Number(m.Groups["n"].Value, 1, MaxTracks, Texts.CueSheet_Parse4);
                if (pending.Count >= MaxTracks) throw Malformed(Texts.CueSheet_Parse5);
                pending.Add(new Pending(number, isData, files.Count - 1, m.Groups["t"].Value));
                continue;
            }

            m = IndexLine.Match(line);
            if (m.Success && pending.Count > 0)
            {
                var badPosition = Texts.CueSheet_badPosition;
                var frames = Number(m.Groups["m"].Value, 0, MaxMinutes, badPosition) * 4500L
                             + Number(m.Groups["s"].Value, 0, 59, badPosition) * 75L
                             + Number(m.Groups["f"].Value, 0, 74, badPosition);
                var idx = Number(m.Groups["i"].Value, 0, 99, Texts.CueSheet_Parse6);
                if (idx == 0) pending[^1].Index0 = frames;
                else if (idx == 1) pending[^1].Index1 = frames;
            }
        }

        if (pending.Count == 0)
            throw new Ps1FormatException(Texts.CueSheet_Parse7);
        if (!pending[0].IsData)
            throw new Ps1FormatException(Texts.CueSheet_Parse8);

        var tracks = new List<CueTrack>(pending.Count);
        foreach (var p in pending)
        {
            if (p.Index1 is not { } i1)
                throw new Ps1FormatException(TextFormat.With(Texts.CueSheet_Parse9, p.Number));
            tracks.Add(new CueTrack(p.Number, p.IsData, p.FileIndex, p.Index0 ?? i1, i1, p.Mode));
        }
        return new CueSheet(files, tracks);
    }

    /// <summary>Finds <paramref name="fileName"/> under <paramref name="cueFolder"/>, ignoring case. Returns the full path or null.</summary>
    public static string? Resolve(string cueFolder, string fileName)
    {
        var current = cueFolder;
        var parts = fileName.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        for (var i = 0; i < parts.Length; i++)
        {
            if (!Directory.Exists(current)) return null;
            var last = i == parts.Length - 1;
            var part = parts[i];
            if (part == ".") continue;
            string? found = null;
            var entries = last ? Directory.EnumerateFiles(current) : Directory.EnumerateDirectories(current);
            foreach (var e in entries)
            {
                if (Path.GetFileName(e).Equals(part, StringComparison.OrdinalIgnoreCase)) { found = e; break; }
            }
            if (found is null) return null;
            current = found;
        }
        return current;
    }
}
