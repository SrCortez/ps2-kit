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
    /// <param name="files">The door of the target; plain acts when null (a pendrive).</param>
    public static void Apply(string root, CheckFix fix, Sharing.ITargetFiles? files = null)
    {
        files ??= Sharing.PermanentFiles.Instance;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new CheckFixException(Texts.DriveCheckFixer_Apply);
        root = Path.GetFullPath(root);

        var target = Inside(root, fix.Target);
        var caseOnly = fix.Source is not null && string.Equals(Path.GetFullPath(fix.Source), target, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(target) || Directory.Exists(target)))
            throw new CheckFixException(TextFormat.With(Texts.DriveCheckFixer_Apply2, DriveChecker.Rel(root, target)));

        switch (fix.Kind)
        {
            case FixKind.CreateFolder:
                files.CreateFolder(target);
                return;

            case FixKind.MoveFile:
            {
                var source = Inside(root, fix.Source);
                if (!File.Exists(source))
                    throw new CheckFixException(TextFormat.With(Texts.DriveCheckFixer_Apply3, DriveChecker.Rel(root, source)));
                files.CreateFolder(Path.GetDirectoryName(target)!);
                MoveFileCaseAware(source, target, files);
                return;
            }

            case FixKind.MoveFolder:
            {
                var source = Inside(root, fix.Source);
                if (!Directory.Exists(source))
                    throw new CheckFixException(TextFormat.With(Texts.DriveCheckFixer_Apply4, DriveChecker.Rel(root, source)));
                if (target.StartsWith(source.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new CheckFixException(Texts.DriveCheckFixer_Apply5);
                files.MoveFolder(source, target);
                return;
            }

            default:
                throw new CheckFixException(Texts.DriveCheckFixer_Apply6);
        }
    }

    /// <summary>File.Move with no overwrite. A rename that only changes letter case goes through a temporary name.</summary>
    private static void MoveFileCaseAware(string source, string target, Sharing.ITargetFiles files)
    {
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase) && !string.Equals(source, target, StringComparison.Ordinal))
        {
            var temp = source + ".ps2kit-renomeando";
            files.Move(source, temp);
            files.Move(temp, target);
            return;
        }
        files.Move(source, target);
    }

    private static string Inside(string root, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new CheckFixException(Texts.DriveCheckFixer_Inside);
        var full = Path.GetFullPath(path);
        var prefix = root.EndsWith('\\') ? root : root + "\\";
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new CheckFixException(Texts.DriveCheckFixer_Inside2);
        return full;
    }
}
