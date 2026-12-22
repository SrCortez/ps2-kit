using System.IO.Compression;

namespace PS2Kit.Core.Redump;

/// <summary>
/// The copy of the Redump list the person chose, kept as <c>ps2.dat</c> in the program's data folder so it does not depend on
/// the Downloads folder. A new list is written as <c>ps2.dat.part</c>, read again in full and only then put in place of the old one.
/// </summary>
/// <param name="folder">Where the copy lives: <c>AppPaths.DataDir\redump</c> in the program.</param>
/// <param name="kind">Which console's list (PlayStation 2 when not said).</param>
public sealed class RedumpStore(string folder, RomListKind? kind = null)
{
    private readonly RomListKind _kind = kind ?? RomListKind.Ps2;
    private string SavedPath => Path.Combine(folder, _kind.FileName);

    /// <summary>Downloads the list from libretro-database (only when the person asks), checks it whole and only then keeps it.</summary>
    public async Task<RedumpList> DownloadAsync(Net.IHttpSource http, CancellationToken ct)
    {
        var address = new Uri(_kind.LibretroUrl);
        var result = await http.GetAsync(address, RedumpList.MaxBytes, ct).ConfigureAwait(false);
        if (!result.IsSuccess || !result.CameFrom(address) || result.Body is not { Length: > 0 } body)
            throw new HttpRequestException(TextFormat.With(Texts.RedumpStore_DownloadFailed, result.Status));
        RedumpList.Read(new MemoryStream(body, writable: false), _kind, ct);   // refuses a bad list before anything is written
        Directory.CreateDirectory(folder);
        var part = SavedPath + ".part";
        try
        {
            await File.WriteAllBytesAsync(part, body, ct).ConfigureAwait(false);
            var list = RedumpList.ReadFile(part, _kind, ct);
            File.Move(part, SavedPath, overwrite: true);
            return list;
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>When the kept list was last written; null when there is none (lets a reader know its copy in memory is old).</summary>
    public DateTime? SavedAtUtc => File.Exists(SavedPath) ? File.GetLastWriteTimeUtc(SavedPath) : null;

    /// <summary>The saved list; null when none was ever chosen. A saved list that no longer reads throws <see cref="RedumpListException"/>.</summary>
    public RedumpList? Load(CancellationToken ct = default)
    {
        if (!File.Exists(SavedPath)) return null;
        try { return RedumpList.ReadFile(SavedPath, _kind, ct); }
        catch (Exception e) when (e is RedumpListException or IOException or UnauthorizedAccessException)
        {
            throw new RedumpListException(RedumpListException.SavedUnreadableText, e);
        }
    }

    /// <summary>Checks the chosen file entirely and only then keeps a copy of it. A bad file leaves the old list as it was.</summary>
    public RedumpList Import(string path, CancellationToken ct = default)
    {
        RedumpList.ReadFile(path, _kind, ct);   // refuses a bad list before anything is written
        Directory.CreateDirectory(folder);
        var part = SavedPath + ".part";
        try
        {
            using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    // Checked a moment ago, but the file may have changed since: anything off is "not a list", never raw.
                    try
                    {
                        using var zip = ZipFile.OpenRead(path);
                        var lists = RedumpList.ListsIn(zip);
                        if (lists.Count != 1) throw new RedumpListException(RedumpListException.NotAListText);
                        using var src = lists[0].Open();
                        CopyLimited(src, dst, ct);
                    }
                    catch (InvalidDataException e) { throw new RedumpListException(RedumpListException.NotAListText, e); }
                }
                else
                {
                    using var src = File.OpenRead(path);
                    CopyLimited(src, dst, ct);
                }
                dst.Flush(true);
            }
            var list = RedumpList.ReadFile(part, _kind, ct);   // the copy itself is what will be read next time
            File.Move(part, SavedPath, overwrite: true);
            return list;
        }
        finally
        {
            try { if (File.Exists(part)) File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void CopyLimited(Stream src, Stream dst, CancellationToken ct)
    {
        var buffer = new byte[81920];
        long total = 0;
        int n;
        while ((n = src.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            total += n;
            if (total > RedumpList.MaxBytes) throw new RedumpListException(RedumpListException.NotAListText);
            dst.Write(buffer, 0, n);
        }
    }
}
