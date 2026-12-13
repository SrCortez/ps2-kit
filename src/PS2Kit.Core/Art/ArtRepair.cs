using System.Text.RegularExpressions;
using PS2Kit.Core.Check;

namespace PS2Kit.Core.Art;

/// <summary>"Corrigir" of the art OPL does not show: converts it to PNG and keeps the originals on the stick.</summary>
public static partial class ArtRepair
{
    /// <summary>At the root, out of <c>ART</c>, so that nothing takes an original for art in use. PS2 Kit never deletes it.</summary>
    public const string FolderName = "ARTES-ORIGINAIS";

    [GeneratedRegex(@"_(?<type>COV2|COV|ICO|LAB|LGO|SCR2|SCR|BG)\.(jpg|png)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TypeAtTheEnd();

    /// <summary>
    /// Converts each of <see cref="CheckFix.Files"/>. An image that fails stays as it was and does not stop the others.
    /// Throws <see cref="CheckFixException"/> with the right count when something was left out.
    /// </summary>
    public static void Apply(string root, CheckFix fix, IArtConverter converter)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new CheckFixException("O pendrive não está mais conectado. Conecte de novo e verifique outra vez.");
        root = Path.GetFullPath(root);
        var artDir = Path.Combine(root, "ART");
        var keepDir = Path.GetFullPath(fix.Target);
        var files = (fix.Files ?? []).Select(Path.GetFullPath)
            // The .png first: when a .jpg of the same slot comes, the good one is already in place and wins.
            .OrderBy(f => !f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (!keepDir.StartsWith(Path.Combine(root, FolderName) + "\\", StringComparison.OrdinalIgnoreCase)
            || files.Any(f => !string.Equals(Path.GetDirectoryName(f), artDir, StringComparison.OrdinalIgnoreCase) || !TypeAtTheEnd().IsMatch(f)))
            throw new CheckFixException("A correção apontava para fora da pasta de artes do pendrive. Nada foi mudado.");

        var failed = new List<string>();
        var done = 0;
        foreach (var file in files)
        {
            try
            {
                ConvertOne(file, keepDir, converter);
                done++;
            }
            catch (IOException e) when ((uint)e.HResult is 0x80070070 or 0x80070027)
            {
                throw new CheckFixException($"O pendrive ficou sem espaço. Converti {done} de {files.Count} artes; as outras ficaram como estavam. " +
                                            "Libere espaço e clique em Corrigir de novo.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!Directory.Exists(root))
                    throw new CheckFixException($"O pendrive foi desconectado. Converti {done} de {files.Count} artes. Conecte de novo e verifique outra vez.");
                failed.Add(Path.GetFileName(file));
            }
        }
        if (failed.Count > 0)
            throw new CheckFixException($"Converti {done} de {files.Count} artes. Não consegui estas, que ficaram como estavam: " +
                                        string.Join(", ", failed.Take(5)) + (failed.Count > 5 ? "…" : "") + ". Escolha essas artes de novo em \"Escolher artes\".");
    }

    /// <summary>At every moment the original is whole in <c>ART</c> or in <paramref name="keepDir"/>.</summary>
    private static void ConvertOne(string file, string keepDir, IArtConverter converter)
    {
        var target = Path.ChangeExtension(file, ".png");
        var isPng = string.Equals(file, target, StringComparison.OrdinalIgnoreCase);
        var part = target + ".part";   // the name the next reading of the stick cleans up
        try
        {
            // A .png already there is what OPL shows today: the .jpg is only put aside.
            var convert = isPng || !File.Exists(target);
            if (convert) converter.Convert(file, Enum.Parse<ArtType>(TypeAtTheEnd().Match(file).Groups["type"].Value, ignoreCase: true), part);
            KeepOriginal(file, keepDir);
            if (convert) File.Move(part, target, overwrite: true);
            if (!isPng) File.Delete(file);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    private static void KeepOriginal(string file, string keepDir)
    {
        Directory.CreateDirectory(keepDir);
        var stem = Path.GetFileNameWithoutExtension(file);
        var ext = Path.GetExtension(file);
        var kept = Path.Combine(keepDir, stem + ext);
        for (int n = 2; File.Exists(kept); n++) kept = Path.Combine(keepDir, $"{stem} ({n}){ext}");
        try
        {
            File.Copy(file, kept, overwrite: false);
            if (new FileInfo(kept).Length != new FileInfo(file).Length) throw new IOException("A cópia da arte original saiu incompleta.");
        }
        catch
        {
            try { File.Delete(kept); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* half a copy; the original is still in ART */ }
            throw;
        }
    }
}
