using System.Security.Cryptography;
using System.Text.Json;
using PS2Kit.Core.Net;

namespace PS2Kit.Core.Ps1;

/// <summary>One third-party file the PS1 feature needs: downloaded from <see cref="Url"/>, never embedded.</summary>
public sealed record Ps1Asset(string Name, string Url, string Sha256, long Size,
    string? What = null, string? Owner = null, string? License = null);

/// <summary>The PS1 files and their expected checksums (loaded from the embedded ps1-sources.json).</summary>
public sealed record Ps1AssetConfig(IReadOnlyList<Ps1Asset> Assets)
{
    public static Ps1AssetConfig LoadDefault()
    {
        using var stream = typeof(Ps1AssetConfig).Assembly.GetManifestResourceStream("ps1-sources.json")
            ?? throw new InvalidOperationException("Recurso ps1-sources.json ausente: reinstale o PS2 Kit.");
        return JsonSerializer.Deserialize<Ps1AssetConfig>(stream)
            ?? throw new InvalidOperationException("ps1-sources.json inválido: reinstale o PS2 Kit.");
    }
}

/// <summary>Paths of the four verified files on disk.</summary>
public sealed record Ps1AssetSet(string PopStarter, string PopsIox, string UsbdIrx, string UsbhdfsdIrx);

/// <summary>
/// A PS1 file could not be downloaded or did not match its checksum. The message is user-facing (pt-BR) and says what
/// to check; the caller adds how to try again.
/// </summary>
public sealed class Ps1AssetException(string message) : Exception(message);

/// <summary>Keeps the PS1 files in a folder: downloads each once, checks SHA-256, never leaves an invalid file.</summary>
public sealed class Ps1AssetStore(IHttpSource http, string folder, Ps1AssetConfig? config = null)
{
    private readonly Ps1AssetConfig _config = config ?? Ps1AssetConfig.LoadDefault();

    public async Task<Ps1AssetSet> EnsureAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in _config.Assets)
            paths[asset.Name] = await EnsureOneAsync(asset, ct).ConfigureAwait(false);

        return new Ps1AssetSet(
            Path(paths, "POPSTARTER.ELF"), Path(paths, "POPS_IOX.PAK"),
            Path(paths, "usbd.irx"), Path(paths, "usbhdfsd.irx"));
    }

    private static string Path(Dictionary<string, string> paths, string name) =>
        paths.TryGetValue(name, out var p)
            ? p
            : throw new InvalidOperationException($"ps1-sources.json não traz {name}: reinstale o PS2 Kit.");

    private async Task<string> EnsureOneAsync(Ps1Asset asset, CancellationToken ct)
    {
        var file = System.IO.Path.Combine(folder, asset.Name);
        if (File.Exists(file))
        {
            if (Matches(File.ReadAllBytes(file), asset)) return file;
            File.Delete(file); // invalid content must not stay, even if the new download fails
        }

        byte[]? body;
        try
        {
            // The size is fixed in the list: one byte more is already another file, and is not read.
            var result = await http.GetAsync(new Uri(asset.Url), asset.Size, ct).ConfigureAwait(false);
            body = result.Status == 200 ? result.Body : null;
        }
        catch (HttpTooLargeException) { throw NotExpected(asset); }
        catch (HttpRequestException) { body = null; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { body = null; } // timeout

        if (body is null || body.Length == 0)
            throw new Ps1AssetException($"Não consegui baixar {asset.Name}. Confira a internet deste computador.");

        if (!Matches(body, asset)) throw NotExpected(asset);

        var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, body);
            File.Move(tmp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        return file;
    }

    /// <summary>The checksum is fixed in the program, so waiting never helps: either the network swapped the file or the source changed it.</summary>
    private static Ps1AssetException NotExpected(Ps1Asset asset) =>
        new($"O arquivo {asset.Name} baixado não é o esperado e foi descartado. {Apps.AppDownloader.FixedSourceChangedText}");

    private static bool Matches(byte[] bytes, Ps1Asset asset) =>
        bytes.LongLength == asset.Size &&
        string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), asset.Sha256, StringComparison.OrdinalIgnoreCase);
}
