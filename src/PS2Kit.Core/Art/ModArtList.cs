using System.Text.Json;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Games;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Art;

/// <param name="Code">The disc code of the translation or mod.</param>
/// <param name="Name">What the mod is called.</param>
/// <param name="Original">The code of the game it was made from (the art source knows this one); null when the mod has art of its
/// own and no original PS2 game (a conversion or a collection).</param>
/// <param name="OriginalName">The name of the original game, shown to the user; it also finds the line by name.</param>
/// <param name="Art">Art made for the mod and kept in our repository; null when the line only names the original.</param>
/// <param name="OtherConsole">The cover of the game of another console the mod is (<c>capaDeOutroConsole</c>); null when there is none.</param>
public sealed record ModArtEntry(GameCode Code, string Name, GameCode? Original, string? OriginalName, ModArt? Art = null,
    OtherConsoleCover? OtherConsole = null)
{
    /// <summary>The line names art of its own: made for the mod, or the cover of a game of another console.</summary>
    public bool HasListedArt => Art is not null || OtherConsole is not null;
}

/// <summary>One picture made for a mod: what it must be byte for byte, so that a changed or spoiled file is never used.</summary>
/// <param name="Sha256">64 hex digits, small letters.</param>
public sealed record ModArtFile(ArtType Type, string Sha256, long Bytes);

/// <summary>
/// Art made for a mod, in <c>listas/artes-de-mods/&lt;Folder&gt;/&lt;TYPE&gt;.png</c> of the project's repository. The address is
/// put together by the program (<see cref="ModArtList.ArtUri"/>): the list never carries one, so it cannot point outside the repository.
/// </summary>
public sealed record ModArt(string Folder, string Author, string License, IReadOnlyList<ModArtFile> Files);

/// <summary>
/// Our own list of translations and mods whose disc code the art source does not know, each with the code of the original game
/// (<c>listas/artes-de-mods.json</c> in the project's repository; only codes and names, no image). The program carries the list of
/// its own version and downloads the current one, so a game added later arrives without a new version of the program.
/// </summary>
public sealed class ModArtList
{
    public const string ResourceName = "artes-de-mods.json";

    /// <summary>The only format this program reads. A list in another format is ignored, not guessed at.</summary>
    public const int FormatVersion = 1;

    /// <summary>The list is a few KB: more than this is not it.</summary>
    public const long MaxBytes = 1024 * 1024;

    /// <summary>Short, so that a game someone just sent in shows up the next day.</summary>
    public static readonly TimeSpan MaxCacheAge = TimeSpan.FromDays(1);

    /// <summary>Most bytes of one picture made for a mod.</summary>
    public const long MaxArtBytes = 2 * 1024 * 1024;

    /// <summary>Most pictures of one mod: one per art type.</summary>
    public const int MaxArtFiles = 8;

    /// <summary>The list is a bonus: a slow server must not hold the screen.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public static ModArtList Empty { get; } = new([]);

    private readonly ILookup<GameCode, ModArtEntry> _byCode;

    private ModArtList(IReadOnlyList<ModArtEntry> entries)
    {
        Entries = entries;
        _byCode = entries.ToLookup(e => e.Code);
    }

    public IReadOnlyList<ModArtEntry> Entries { get; }

    /// <summary>
    /// The entry with this code and the same name (see <see cref="TitleKey"/>); null when there is none. With more than one, the one
    /// with art made for the mod comes first, then the one with the cover of a game of another console, then the others.
    /// </summary>
    public ModArtEntry? FindByName(GameCode code, string? title)
    {
        var key = TitleKey.Normalize(title);
        return key.Length == 0 ? null : _byCode[code]
            .Where(e => TitleKey.Normalize(e.Name) == key || TitleKey.Normalize(e.OriginalName) == key)
            .OrderBy(e => e.Art is not null ? 0 : e.OtherConsole is not null ? 1 : 2).FirstOrDefault();
    }

    /// <summary>
    /// The entry with this code, whatever the name. Null when the lines of the code point to more than one thing (another original
    /// game, or other art of its own): mods reuse codes, and then only the name can tell which one it is.
    /// </summary>
    public ModArtEntry? FindByCode(GameCode code)
    {
        var entries = _byCode[code].ToList();
        return entries.Select(e => (e.Original, e.Art?.Folder, e.OtherConsole)).Distinct().Count() == 1 ? entries[0] : null;
    }

    /// <summary>
    /// Where a picture made for a mod is: the folder of the list (<see cref="ProductInfo.ModArtListUrl"/>) +
    /// <c>artes-de-mods/&lt;folder&gt;/&lt;TYPE&gt;.png</c>.
    /// </summary>
    public static Uri ArtUri(string folder, ArtType type) => new(new Uri(ProductInfo.ModArtListUrl), $"artes-de-mods/{folder}/{type}.png");

    /// <summary>The list that came with this version of the program.</summary>
    public static ModArtList LoadBuiltIn()
    {
        using var stream = typeof(ModArtList).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return Empty;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return TryParse(copy.ToArray()) ?? Empty;
    }

    public static Task<ModArtList> LoadAsync(IHttpSource http, CancellationToken ct) => LoadAsync(http, AppPaths.CacheDir, ct);

    /// <summary>
    /// The downloaded list when it is under a day old; otherwise a new download; without one, the old download, and then the list of
    /// the program itself. Never fails for lack of internet or a bad answer; only the user's cancellation throws.
    /// </summary>
    public static async Task<ModArtList> LoadAsync(IHttpSource http, string cacheDir, CancellationToken ct, TimeSpan? patience = null)
    {
        var file = Path.Combine(cacheDir, "titles", ResourceName);
        var cached = ReadCache(file, out var age);
        if (cached is not null && age < MaxCacheAge) return cached;

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(patience ?? Patience);
        try
        {
            var result = await http.GetAsync(new Uri(ProductInfo.ModArtListUrl), MaxBytes, limit.Token).ConfigureAwait(false);
            // Only a body that really is the list is trusted and kept, not the page of a hotel's Wi-Fi.
            if (result is { Status: 200, Body: { Length: > 0 } body } && TryParse(body) is { } fresh)
            {
                TryWriteCache(file, body);
                return fresh;
            }
        }
        catch (HttpRequestException) { }
        catch (IOException) { }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return cached ?? LoadBuiltIn();
    }

    /// <summary>
    /// Null when the bytes are not a list in this format. An entry without a name, or without any of a valid original (code and name),
    /// valid art of its own and a valid cover of another console, is left out; bad art (or a bad cover of another console) takes away
    /// only that. One bad line must not take the others away.
    /// </summary>
    public static ModArtList? TryParse(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.AsMemory(json.AsSpan().StartsWith((byte[])[0xEF, 0xBB, 0xBF]) ? 3 : 0));
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("versao", out var version)
                || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != FormatVersion
                || !doc.RootElement.TryGetProperty("jogos", out var games) || games.ValueKind != JsonValueKind.Array) return null;

            var entries = new List<ModArtEntry>();
            foreach (var game in games.EnumerateArray())
            {
                if (game.ValueKind != JsonValueKind.Object) continue;
                if (!GameCode.TryParse(Text(game, "codigo"), out var code) || Text(game, "nome") is not { } name) continue;
                var originalName = Text(game, "nomeOriginal");
                GameCode? original = GameCode.TryParse(Text(game, "original"), out var o) && o != code && originalName is not null ? o : null;
                var art = game.TryGetProperty("artes", out var arts) ? ReadArt(arts) : null;
                var other = game.TryGetProperty("capaDeOutroConsole", out var cover) ? ReadOtherConsole(cover) : null;
                if (original is null && art is null && other is null) continue;
                entries.Add(new ModArtEntry(code, name, original, originalName, art, other));
            }
            return new ModArtList(entries);
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }   // text that is not valid UTF-8 (a file saved as ANSI) only fails when it is read
    }

    /// <summary>Null when anything of the art breaks a rule (see <c>docs/artes-pelo-nome.md</c>): the line then has no art.</summary>
    private static ModArt? ReadArt(JsonElement arts)
    {
        if (arts.ValueKind != JsonValueKind.Object
            || Raw(arts, "pasta") is not { } folder || !IsFolder(folder)
            || Text(arts, "autor") is not { } author || Text(arts, "licenca") is not { } license
            || !arts.TryGetProperty("arquivos", out var list) || list.ValueKind != JsonValueKind.Array
            || list.GetArrayLength() is < 1 or > MaxArtFiles) return null;

        var files = new List<ModArtFile>();
        foreach (var file in list.EnumerateArray())
        {
            if (file.ValueKind != JsonValueKind.Object
                || Raw(file, "tipo") is not { } typeName || !Enum.GetNames<ArtType>().Contains(typeName, StringComparer.Ordinal)
                || Raw(file, "sha256") is not { Length: 64 } sha || !sha.All(char.IsAsciiHexDigit)
                || !file.TryGetProperty("bytes", out var size) || size.ValueKind != JsonValueKind.Number
                || !size.TryGetInt64(out var bytes) || bytes is < 1 or > MaxArtBytes) return null;
            var type = Enum.Parse<ArtType>(typeName);
            if (files.Any(f => f.Type == type)) return null;
            files.Add(new ModArtFile(type, sha.ToLowerInvariant(), bytes));
        }
        return new ModArt(folder, author, license, files);
    }

    /// <summary>
    /// The cover of a game of another console, read as written (see <see cref="OtherConsoleCovers.IsConsole"/> and
    /// <see cref="OtherConsoleCovers.IsFileName"/>); null when it breaks a rule: the line then has no such cover.
    /// </summary>
    private static OtherConsoleCover? ReadOtherConsole(JsonElement cover) =>
        cover.ValueKind == JsonValueKind.Object
        && Raw(cover, "console") is { } console && OtherConsoleCovers.IsConsole(console)
        && Raw(cover, "arquivo") is { } file && OtherConsoleCovers.IsFileName(file)
            ? new OtherConsoleCover(console, file) : null;

    /// <summary>Small letters, digits and "-", up to 60: never a way out of <c>artes-de-mods/</c>.</summary>
    private static bool IsFolder(string folder) =>
        folder.Length is >= 1 and <= 60 && folder.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    private static string? Text(JsonElement game, string property) =>
        Raw(game, property) is { } text && !string.IsNullOrWhiteSpace(text) && text.Length <= 200 && !text.Any(char.IsControl)
            ? text.Trim() : null;

    /// <summary>
    /// The text as written, or null. Text that cannot be read (a file saved as ANSI, half a character) throws on purpose: such a file
    /// is not trusted line by line, and <see cref="TryParse"/> then says it is not the list (the one before it stays in use).
    /// </summary>
    private static string? Raw(JsonElement game, string property) =>
        game.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static ModArtList? ReadCache(string file, out TimeSpan age)
    {
        age = TimeSpan.MaxValue;
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > MaxBytes) return null;
            age = DateTime.UtcNow - File.GetLastWriteTimeUtc(file);
            if (age < TimeSpan.Zero) age = TimeSpan.MaxValue;   // a clock set back must not keep an old list forever
            return TryParse(File.ReadAllBytes(file));
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static void TryWriteCache(string file, byte[] body)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(tmp, body);
            File.Move(tmp, file, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
