using PS2Kit.Core.Games;

namespace PS2Kit.Core.Ps1;

/// <summary>Where a PS1 disc comes from.</summary>
public enum Ps1SourceKind { Cue, Zip, Vcd }

/// <summary>
/// One disc of a PS1 game. <see cref="Path"/> is the .cue, .zip or .vcd; <see cref="VcdBytes"/> is the size of the
/// final VCD (1 MiB header plus the BINs, or the file length for a ready .vcd).
/// </summary>
public sealed record Ps1Disc(int Number, Ps1SourceKind Kind, string Path, long VcdBytes, DateTime ModifiedUtc);

/// <summary>
/// A PS1 game of the library, with its discs in order. <see cref="Key"/> is the full path of disc 1. A row that
/// cannot be used (for example a .7z or a .bin without .cue) has a <see cref="Problem"/>, its file as the key and,
/// when it is not a disc at all, no discs. <see cref="Note"/> is a remark that does not stop the game (for example a
/// .cue whose .bin names were corrected); it comes last and is optional, so a job saved before it still loads.
/// </summary>
public sealed record Ps1Game(string Key, string Name, string OplTitle, IReadOnlyList<Ps1Disc> Discs, GameCode? Code,
    string? Problem, string? Note = null)
{
    public long SizeBytes => Discs.Sum(d => d.VcdBytes);
    public bool MultiDisc => Discs.Count > 1;
}
