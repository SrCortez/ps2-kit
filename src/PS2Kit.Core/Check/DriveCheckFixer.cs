namespace PS2Kit.Core.Check;

/// <summary>A fix that could not be applied; the message is pt-BR and says what to do.</summary>
public sealed class CheckFixException(string message) : Exception(message);

/// <summary>
/// Applies one <see cref="CheckFix"/> from <see cref="DriveChecker"/>. Everything is checked again at the moment of the
/// change: both paths inside the checked root, the source still there, the target still free. It never deletes and
/// never overwrites.
/// </summary>
public static class DriveCheckFixer
{
    public static void Apply(string root, CheckFix fix)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new CheckFixException("O pendrive não está mais conectado. Conecte de novo e verifique outra vez.");
        root = Path.GetFullPath(root);

        var target = Inside(root, fix.Target);
        var caseOnly = fix.Source is not null && string.Equals(Path.GetFullPath(fix.Source), target, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(target) || Directory.Exists(target)))
            throw new CheckFixException($"Já existe \"{DriveChecker.Rel(root, target)}\". Nada foi mudado; verifique de novo.");

        switch (fix.Kind)
        {
            case FixKind.CreateFolder:
                Directory.CreateDirectory(target);
                return;

            case FixKind.MoveFile:
            {
                var source = Inside(root, fix.Source);
                if (!File.Exists(source))
                    throw new CheckFixException($"\"{DriveChecker.Rel(root, source)}\" não existe mais. Verifique de novo.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                MoveFileCaseAware(source, target);
                return;
            }

            case FixKind.MoveFolder:
            {
                var source = Inside(root, fix.Source);
                if (!Directory.Exists(source))
                    throw new CheckFixException($"A pasta \"{DriveChecker.Rel(root, source)}\" não existe mais. Verifique de novo.");
                if (target.StartsWith(source.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new CheckFixException("Não dá para mover uma pasta para dentro dela mesma.");
                Directory.Move(source, target);
                return;
            }

            default:
                throw new CheckFixException("Correção desconhecida. Nada foi mudado.");
        }
    }

    /// <summary>File.Move with no overwrite. A rename that only changes letter case goes through a temporary name.</summary>
    private static void MoveFileCaseAware(string source, string target)
    {
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase) && !string.Equals(source, target, StringComparison.Ordinal))
        {
            var temp = source + ".ps2kit-renomeando";
            File.Move(source, temp, overwrite: false);
            File.Move(temp, target, overwrite: false);
            return;
        }
        File.Move(source, target, overwrite: false);
    }

    private static string Inside(string root, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new CheckFixException("Correção sem caminho. Nada foi mudado.");
        var full = Path.GetFullPath(path);
        var prefix = root.EndsWith('\\') ? root : root + "\\";
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new CheckFixException("A correção apontava para fora do pendrive verificado. Nada foi mudado.");
        return full;
    }
}
