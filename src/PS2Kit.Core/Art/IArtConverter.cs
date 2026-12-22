namespace PS2Kit.Core.Art;

/// <summary>The image cannot be used; the message is pt-BR and says what to do. An IOException, so each art slot fails alone.</summary>
public sealed class ArtConvertException(string message) : IOException(message);

/// <summary>How the picture was fitted to the size of its type.</summary>
public enum ArtFit
{
    /// <summary>Goes to the stick as it is, byte for byte (the converter never says this: it always redraws).</summary>
    Untouched,
    /// <summary>Only the size or the format changed: the proportion was already the type's.</summary>
    Resized,
    /// <summary>The edges were cut, at the centre, to reach the type's proportion.</summary>
    Cropped,
    /// <summary>The picture went in whole, with bars on two sides.</summary>
    Padded,
}

/// <summary>Size of the picture written and how it was fitted.</summary>
public sealed record ArtConversion(int Width, int Height, ArtFit Fit);

/// <summary>Turns any PNG or JPG into a PNG that OPL shows. The Core has no image library: the App brings this.</summary>
public interface IArtConverter
{
    /// <summary>
    /// Writes to <paramref name="targetPath"/> (replacing it) the picture in the size of <paramref name="type"/>. Never
    /// changes the source. Throws <see cref="ArtConvertException"/> when the picture is no good.
    /// </summary>
    ArtConversion Convert(string sourcePath, ArtType type, string targetPath);
}
