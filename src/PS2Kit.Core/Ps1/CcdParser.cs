using System.Globalization;
using System.Text.RegularExpressions;

namespace PS2Kit.Core.Ps1;

/// <summary>
/// Reads the CloneCD sheet (.ccd) of a PS1 image (.img, 2352-byte sectors, like a .bin). Only the <c>[TRACK n]</c>
/// sections matter: <c>MODE=</c> (0 music, 1 or 2 data) and <c>INDEX 0=</c>/<c>INDEX 1=</c>, sectors counted from the
/// start of the .img. The .sub is not used. Format read in pcsx_rearmed, <c>libpcsxcore/cdriso.c</c>, <c>parseccd</c>.
/// </summary>
public static partial class CcdParser
{
    public static string NoTracksText => Texts.CcdParser_NoTracksText;
    public static string MalformedText => Texts.CcdParser_MalformedText;
    public static string MissingImgText => Texts.CcdParser_MissingImgText;
    private static string FirstNotData => Texts.CcdParser_FirstNotData;

    /// <summary>A sector count far above any CD (about 360 000), far below what would overflow.</summary>
    private const int MaxSector = 10_000_000;

    [GeneratedRegex(@"^\[\s*(?<name>[^\]]*?)\s*\]$", RegexOptions.CultureInvariant)]
    private static partial Regex Section();

    [GeneratedRegex(@"^TRACK\s+(?<n>\S+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrackSection();

    private sealed class Pending(int number)
    {
        public int Number { get; } = number;
        public int? Mode { get; set; }
        public long? Index0 { get; set; }
        public long? Index1 { get; set; }
    }

    /// <summary>
    /// The tracks of a CloneCD sheet as a <see cref="CueSheet"/> with one file (<paramref name="imgName"/>), so the rest of
    /// the program does not care where it came from. Throws <see cref="Ps1FormatException"/>.
    /// </summary>
    public static CueSheet Parse(string text, string imgName)
    {
        var tracks = new List<Pending>();
        Pending? current = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0) continue;

            var section = Section().Match(line);
            if (section.Success)
            {
                current = null;
                var track = TrackSection().Match(section.Groups["name"].Value);
                if (!track.Success) continue;   // [CloneCD], [Disc], [Session n], [Entry n]: not needed
                var number = Number(track.Groups["n"].Value, 1, CueParser.MaxTracks);
                if (tracks.Count >= CueParser.MaxTracks || tracks.Count > 0 && number <= tracks[^1].Number)
                    throw new Ps1FormatException(MalformedText);
                tracks.Add(current = new Pending(number));
                continue;
            }
            if (current is null) continue;

            var eq = line.IndexOf('=');
            if (eq < 0) continue;
            var key = string.Join(' ', line[..eq].Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
            var value = line[(eq + 1)..].Trim();
            switch (key)
            {
                case "MODE": current.Mode = Number(value, 0, 2); break;
                case "INDEX 0": current.Index0 = Number(value, 0, MaxSector); break;
                case "INDEX 1": current.Index1 = Number(value, 0, MaxSector); break;
            }
        }

        if (tracks.Count == 0) throw new Ps1FormatException(NoTracksText);
        var result = new List<CueTrack>(tracks.Count);
        long previous = -1;
        foreach (var p in tracks)
        {
            if (p.Mode is not { } mode || p.Index1 is not { } i1) throw new Ps1FormatException(MalformedText);
            var i0 = p.Index0 ?? i1;
            if (i0 > i1 || i0 <= previous) throw new Ps1FormatException(MalformedText);
            previous = i1;
            var isData = mode != 0;
            result.Add(new CueTrack(p.Number, isData, 0, i0, i1, mode switch { 1 => "MODE1/2352", 2 => "MODE2/2352", _ => "AUDIO" }));
        }
        if (!result[0].IsData) throw new Ps1FormatException(FirstNotData);
        return new CueSheet([imgName], result);
    }

    private static int Number(string digits, int min, int max) =>
        digits.Length > 0 && digits.All(char.IsAsciiDigit) &&
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n
            : throw new Ps1FormatException(MalformedText);
}
