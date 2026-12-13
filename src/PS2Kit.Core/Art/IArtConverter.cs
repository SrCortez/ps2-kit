namespace PS2Kit.Core.Art;

/// <summary>The image cannot be used; the message is pt-BR and says what to do. An IOException, so each art slot fails alone.</summary>
public sealed class ArtConvertException(string message) : IOException(message);

/// <summary>Turns any PNG or JPG into a PNG that OPL shows. The Core has no image library: the App brings this.</summary>
public interface IArtConverter
{
    /// <summary>
    /// Writes to <paramref name="targetPath"/> (replacing it) the picture in the size of <paramref name="type"/>. Never
    /// changes the source. Throws <see cref="ArtConvertException"/> when the picture is no good.
    /// </summary>
    void Convert(string sourcePath, ArtType type, string targetPath);
}
