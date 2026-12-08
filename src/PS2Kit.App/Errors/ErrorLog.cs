using System.Text;
using PS2Kit.Core.Cache;

namespace PS2Kit.App.Errors;

/// <summary>
/// The error record: <c>erros.log</c> in the log folder, swapped for <c>erros.1.log</c> above 1 MB. Writing it never throws:
/// a record that cannot be written must not take the program (or the operation that failed) down.
/// </summary>
public sealed class ErrorLog(string folder)
{
    private const long MaxBytes = 1_048_576;
    private const string FileName = "erros.log";
    private const string OldFileName = "erros.1.log";
    private static readonly object Gate = new();
    private static readonly Lazy<ErrorLog> DefaultLog = new(() => new ErrorLog(AppPaths.LogDir));

    private static ErrorLog? _override;

    public static ErrorLog Default => _override ?? DefaultLog.Value;

    /// <summary>Tests point the shared record at a folder of their own, so they never write to the real one.</summary>
    internal static void UseFolderForTests(string folder) => _override = new ErrorLog(folder);

    public string Folder { get; } = folder;

    public void Write(ErrorInfo info, Exception? e)
    {
        try
        {
            var entry = new StringBuilder()
                .AppendLine(DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture))
                .AppendLine($"Version: {AppInfo.Version}")
                .AppendLine($"What: {info.What}")
                .AppendLine($"Safe: {info.Safe}")
                .AppendLine($"Do: {info.Do}")
                .AppendLine($"Details: {info.Details}");
            // Details usually hold the whole exception already, inner ones included (see ErrorText): it is written once.
            if (e?.ToString().TrimEnd() is { } full && !info.Details.Contains(full, StringComparison.Ordinal)) entry.AppendLine($"Exception: {full}");
            entry.AppendLine(new string('-', 60));
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var path = Path.Combine(Folder, FileName);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes) File.Move(path, Path.Combine(Folder, OldFileName), overwrite: true);
                File.AppendAllText(path, entry.ToString(), new UTF8Encoding(false));
            }
        }
        catch (Exception)
        {
            // Deliberately swallowed: see the class summary.
        }
    }
}
