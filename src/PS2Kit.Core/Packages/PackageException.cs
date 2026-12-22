namespace PS2Kit.Core.Packages;

/// <summary>Why a .zip or .7z cannot give the program a PS2 ISO.</summary>
public enum PackageProblem { NoIso, OtherFormat, SeveralIsos, Password, Damaged, UnsupportedMethod, OutOfMemory, BadImageSize }

/// <summary>A package that cannot be read as a game. The message, in pt-BR, says what to do.</summary>
public sealed class PackageException(PackageProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public PackageProblem Problem { get; } = problem;

    /// <summary>The text of the table "Erros" of the design; <paramref name="isos"/> only for <see cref="PackageProblem.SeveralIsos"/>.</summary>
    public static PackageException Of(PackageProblem problem, int isos = 0, Exception? inner = null) =>
        new(problem, TextOf(problem, isos), inner);

    public static string TextOf(PackageProblem problem, int isos = 0) => problem switch
    {
        PackageProblem.NoIso => Texts.PackageException_TextOf,
        PackageProblem.OtherFormat => Texts.PackageException_TextOf2,
        PackageProblem.SeveralIsos => TextFormat.With(Texts.PackageException_TextOf3, isos),
        PackageProblem.Password => Texts.PackageException_TextOf4,
        PackageProblem.Damaged => Texts.PackageException_TextOf5,
        PackageProblem.UnsupportedMethod => Texts.PackageException_TextOf6,
        PackageProblem.OutOfMemory => Texts.PackageException_TextOf7,
        PackageProblem.BadImageSize => Texts.PackageException_TextOf8,
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };
}
