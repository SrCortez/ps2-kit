namespace PS2Kit.Core.Art;

/// <summary>One downloadable image for a slot; <see cref="CachePath"/> is where it lives once downloaded.</summary>
public sealed record ArtOption(ArtType Slot, Uri Source, string CachePath)
{
    /// <summary>
    /// What the file must be, byte for byte (64 hex digits, small letters), for art made for a mod (<see cref="ModArt"/>); null for
    /// the art base. With it the download must have <see cref="Bytes"/>, this SHA-256, be a PNG and one OPL shows, or it is not used.
    /// </summary>
    public string? Sha256 { get; init; }

    /// <summary>The exact size of the file, with <see cref="Sha256"/>.</summary>
    public long? Bytes { get; init; }

    /// <summary>
    /// The cover of a game of another console (<see cref="OtherConsoleCovers"/>); null for the others. With it the download follows the
    /// links of that base and the picture is always redrawn to the size of the type (it is lying down, the cover of OPL stands up).
    /// </summary>
    public OtherConsoleCover? OtherConsole { get; init; }
}
