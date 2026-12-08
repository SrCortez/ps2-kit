using PS2Kit.Core.Games;

namespace PS2Kit.Core.Library;

/// <summary>One ISO in the library. <c>Code</c> is null when the file could not be identified; <c>Problem</c> says why.</summary>
public sealed record LibraryGame(string Path, string Name, long SizeBytes, DateTime ModifiedUtc,
    GameCode? Code, DiscMedia? Media, string? Problem);
