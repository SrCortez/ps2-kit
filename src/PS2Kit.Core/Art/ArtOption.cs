namespace PS2Kit.Core.Art;

/// <summary>One downloadable image for a slot; <see cref="CachePath"/> is where it lives once downloaded.</summary>
public sealed record ArtOption(ArtType Slot, Uri Source, string CachePath);
