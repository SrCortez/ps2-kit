using System.Globalization;
using System.Text;
using PS2Kit.Core.Cache;
using PS2Kit.Core.Disks;

namespace PS2Kit.Core.Formatting;

/// <summary>One line per event of every formatting. Writing it never throws: the formatting result matters more.</summary>
public sealed class DiskLog(string file)
{
    /// <summary>Serials and ids shorter than this are not searched for in the result text; their own column is always masked.</summary>
    private const int MinHiddenInText = 6;

    public string FilePath { get; } = file;

    /// <summary><c>discos.log</c> in the log folder of the process that calls this: see docs/formatacao.md, "Log".</summary>
    public static DiskLog Default() => new(Path.Combine(AppPaths.LogDir, "discos.log"));

    /// <param name="disk">Null while the disk was not found in the catalog; <paramref name="expected"/> is used then.</param>
    public void Write(DiskInfo? disk, DiskIdentity expected, ProfileId profile, FormatStage stage, string result)
    {
        try
        {
            var serial = disk is null ? expected.Serial : disk.Serial;
            // Windows texts may carry the serial or the UniqueId (which may contain the serial). A short one ("0", "AA")
            // is left alone: replacing it would eat error codes and sizes, and it identifies nothing.
            foreach (var secret in new[] { expected.UniqueId, disk?.UniqueId, expected.Serial, disk?.Serial })
                if (!string.IsNullOrWhiteSpace(secret) && secret.Length >= MinHiddenInText)
                    result = result.Replace(secret, Mask(secret), StringComparison.OrdinalIgnoreCase);

            var line = string.Create(CultureInfo.InvariantCulture,
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} | disco {expected.Number} | {disk?.Model ?? "modelo desconhecido"} | {disk?.SizeBytes ?? expected.SizeBytes} bytes | série {Mask(serial)} | {profile} | {stage} | {result}");
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, OneLine(line) + Environment.NewLine, new UTF8Encoding(false));
        }
        catch (Exception)
        {
            // See the class summary.
        }
    }

    /// <summary>Only the last 4 characters; nothing at all when there are no more than that.</summary>
    private static string Mask(string? serial) =>
        string.IsNullOrWhiteSpace(serial) ? "(sem)" : serial.Length <= 4 ? "****" : "****" + serial[^4..];

    private static string OneLine(string text) => string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c));
}
