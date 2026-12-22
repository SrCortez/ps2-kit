using System.Text.Json;

namespace PS2Kit.Core.Snes;

/// <summary>
/// Remembers what <see cref="SnesRom.Read"/> found in each image (title, CRC, size), by path, size and date of the file, so
/// a folder with thousands of ROMs is read whole only once. Kept in a file of the program's own data; a file that does not
/// read is the same as none. Only an image without problem is remembered: a problem is looked at again.
/// </summary>
public sealed class SnesRomCache(string? file)
{
    private const int FormatVersion = 1;
    private const int MaxEntries = 50_000;
    private const long MaxFileBytes = 32L * 1024 * 1024;

    private sealed record Entry(string Path, long FileBytes, long ModifiedTicks, long RomBytes, string? HeaderTitle, uint Crc32,
        bool CopierHeader, string? EntryInZip);
    private sealed record Saved(int Version, List<Entry> Roms);

    private readonly Lock _lock = new();
    private Dictionary<string, Entry>? _known;
    private bool _dirty;

    /// <summary>What is known of <paramref name="path"/>, or the fresh reading of it (then remembered).</summary>
    public SnesRomInfo Get(string path)
    {
        long bytes, ticks;
        try
        {
            var info = new FileInfo(path);
            bytes = info.Length;
            ticks = info.LastWriteTimeUtc.Ticks;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return SnesRom.Read(path); }

        lock (_lock)
        {
            if (Known().TryGetValue(path, out var e) && e.FileBytes == bytes && e.ModifiedTicks == ticks)
                return new SnesRomInfo(path, Path.GetFileName(path), e.RomBytes, e.HeaderTitle, e.Crc32, e.CopierHeader, e.EntryInZip, null);
        }
        var rom = SnesRom.Read(path);
        if (rom.Problem is null)
        {
            lock (_lock)
            {
                var known = Known();
                if (known.Count >= MaxEntries) known.Clear();
                known[path] = new Entry(path, bytes, ticks, rom.RomBytes, rom.HeaderTitle, rom.Crc32, rom.CopierHeader, rom.EntryInZip);
                _dirty = true;
            }
        }
        return rom;
    }

    /// <summary>Writes what was learned since the last time. A failure only costs the next reading.</summary>
    public void Save()
    {
        if (file is null) return;
        lock (_lock)
        {
            if (!_dirty || _known is null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var tmp = file + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(new Saved(FormatVersion, [.. _known.Values])));
                File.Move(tmp, file, overwrite: true);
                _dirty = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* read again next time */ }
        }
    }

    private Dictionary<string, Entry> Known()
    {
        if (_known is not null) return _known;
        _known = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (file is not null && File.Exists(file) && new FileInfo(file).Length <= MaxFileBytes
                && JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is { Version: FormatVersion, Roms: { } roms })
            {
                foreach (var e in roms.Take(MaxEntries))
                    if (e is { Path: { Length: > 0 } }) _known[e.Path] = e;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { _known.Clear(); }
        return _known;
    }
}
