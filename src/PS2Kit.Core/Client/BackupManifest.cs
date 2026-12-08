using PS2Kit.Core.Drive;
using PS2Kit.Core.Formatting;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Client;

public enum BackupItemKind { Game, Art, OplFolder, Stray }

/// <param name="RelativePath">Path under the stick root (and under the backup folder), with the OS separator.</param>
/// <param name="Sha256">Lowercase hex of what was read from the stick.</param>
public sealed record BackupFile(string RelativePath, long SizeBytes, string Sha256);

/// <param name="Key">Game: <see cref="StickExam.KeyOf"/>; art: <c>art:CODE</c>; folders and strays: <c>opl:PATH</c> / <c>stray:PATH</c>.</param>
public sealed record BackupItem(
    string Key, BackupItemKind Kind, string? Title, GameCode? Code, GameStorage? Storage, DiscMedia? Media,
    string? UlName, IReadOnlyList<BackupFile> Files);

/// <summary>The record this program leaves in a backup folder: proves the folder is ours and says what it holds.</summary>
public sealed record BackupManifest(
    string Program, int Version, string Id, DateTime CreatedUtc, StickFacts Stick, ProfileId Profile,
    IReadOnlyList<BackupItem> Items)
{
    public const string FileName = "PS2 Kit - registro.json";
    public const string ProgramMark = "PS2 Kit";

    /// <summary>Serial of the stick after formatting, once known.</summary>
    public uint? SerialAfter { get; init; }

    public string? JobId { get; init; }
}
