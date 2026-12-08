using System.Runtime.CompilerServices;
using PS2Kit.App.Errors;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>
/// Every test of this assembly records its errors in a temp folder, never in the real record folder of the user.
/// The folder is read by <see cref="Folder"/> for the tests that check what was recorded.
/// </summary>
internal static class TestErrorLog
{
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "ps2kit-tests-errlog-" + Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void Init() => ErrorLog.UseFolderForTests(Folder);

    /// <summary>What the shared record holds now (empty when nothing was written).</summary>
    public static string Read()
    {
        // Other test classes write the same record at the same time: read it without taking the file away from the writer
        // (a plain ReadAllText fails with a sharing violation while an append is open), and include the rotated file.
        return ReadShared("erros.1.log") + ReadShared("erros.log");
    }

    private static string ReadShared(string name)
    {
        var path = Path.Combine(Folder, name);
        if (!File.Exists(path)) return "";
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (FileNotFoundException)
            {
                return "";
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(5);   // the writer holds the file for a moment (or it was just rotated away)
            }
        }
    }
}
