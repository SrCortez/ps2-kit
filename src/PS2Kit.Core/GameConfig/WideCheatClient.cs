using System.Text;
using PS2Kit.Core.About;
using PS2Kit.Core.Games;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.GameConfig;

public enum WideCheatStatus { Found, NotInBase, Offline, SiteRefused, NotACheatFile }

public enum DiscMatch { Unknown, Same, Different }

/// <param name="HookMissing">The game's boot program does not have what the Mastercode looks for: the cheat may do nothing.</param>
/// <param name="OldCopyFrom">Set when the site could not be reached and an old copy was used: the day it was downloaded.</param>
public sealed record WideCheatAnswer(WideCheatStatus Status, WideCheat? Cheat = null, DiscMatch Match = DiscMatch.Unknown,
    bool HookMissing = false, DateTimeOffset? OldCopyFrom = null);

/// <summary>Downloads the widescreen cheat of one game, only when asked, and keeps it for a day.</summary>
public sealed class WideCheatClient(IHttpSource http, string cacheDir, Func<DateTimeOffset> now, CheatSourceConfig? config = null)
{
    /// <summary>A cheat withdrawn from the collection must not live on here for long.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private readonly CheatSourceConfig _config = config ?? CheatSourceConfig.LoadDefault();

    public bool Enabled => _config.Enabled;

    /// <summary>github.com/owner/repo, for the "Fonte:" line.</summary>
    public string SourceName => Credits.RepositoryOf(_config.WidePattern) ?? new Uri(_config.WidePattern).Host;

    /// <param name="elf">The boot program of the game on the stick; asked only when a cheat was found and can be compared with it.</param>
    public async Task<WideCheatAnswer> FindAsync(GameCode code, Func<BootElf?> elf, CancellationToken ct)
    {
        if (!Enabled) throw new InvalidOperationException(Texts.WideCheatClient_FindAsync);
        ct.ThrowIfCancellationRequested();
        var path = Path.Combine(cacheDir, code.Value + ".cht");
        var copy = ReadCopy(path);
        // A copy "from the future" (the clock was wrong) is not fresh.
        if (copy is { } fresh && now() - fresh.When is var age && age >= TimeSpan.Zero && age < MaxAge)
            return Compare(fresh.Cheat, null, elf);

        WideCheatStatus failure;
        try
        {
            var address = _config.UriFor(code);
            var result = await http.GetAsync(address, (long)_config.MaxBytes, ct).ConfigureAwait(false);
            // The cheat goes into the game's memory: one that came from another address is not from the base.
            if (!result.CameFrom(address)) result = result with { Status = 502, Body = null };
            if (result.Status == 404)
            {
                DeleteCopy(path);
                return new WideCheatAnswer(WideCheatStatus.NotInBase);
            }
            if (result is { IsSuccess: true, Body: { } body })
            {
                var text = CheatFile.Decode(body);
                if (WideCheatFile.Read(text) is { } cheat)
                {
                    SaveCopy(path, body);
                    return Compare(cheat, null, elf);
                }
                // A cheat file that only has the Mastercode has nothing about widescreen; anything else is not a cheat file.
                return new WideCheatAnswer(CheatFile.Parse(text).Cheats.Count > 0 ? WideCheatStatus.NotInBase : WideCheatStatus.NotACheatFile);
            }
            failure = WideCheatStatus.SiteRefused;
        }
        catch (HttpTooLargeException) { return new WideCheatAnswer(WideCheatStatus.NotACheatFile); }
        catch (HttpRequestException) { failure = WideCheatStatus.Offline; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { failure = WideCheatStatus.Offline; } // the request timed out

        return copy is { } old ? Compare(old.Cheat, old.When, elf) : new WideCheatAnswer(failure);
    }

    private static WideCheatAnswer Compare(WideCheat cheat, DateTimeOffset? oldCopy, Func<BootElf?> elf)
    {
        var program = cheat.ElfCrc is null && cheat.Hooks.Count == 0 ? null : elf();
        var match = cheat.ElfCrc is not { } wanted || program is null ? DiscMatch.Unknown
            : wanted == program.Crc ? DiscMatch.Same : DiscMatch.Different;
        var hookMissing = program is not null && cheat.Hooks.Count > 0 && cheat.Hooks.All(h => program.HasHook(h) == false);
        return new WideCheatAnswer(WideCheatStatus.Found, cheat, match, hookMissing, oldCopy);
    }

    // ---- The cache: never a reason to fail, the cheat is already in memory

    private static (WideCheat Cheat, DateTimeOffset When)? ReadCopy(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return WideCheatFile.Read(CheatFile.Decode(File.ReadAllBytes(path))) is { } cheat
                ? (cheat, new DateTimeOffset(File.GetLastWriteTimeUtc(path))) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private void SaveCopy(string path, byte[] body)
    {
        var part = path + ".tmp";
        try
        {
            Directory.CreateDirectory(cacheDir);
            File.WriteAllBytes(part, body);
            File.SetLastWriteTimeUtc(part, now().UtcDateTime);
            File.Move(part, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void DeleteCopy(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
