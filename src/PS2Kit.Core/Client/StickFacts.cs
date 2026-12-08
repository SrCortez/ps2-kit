using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Client;

/// <summary>What is known about the volume of the stick being updated.</summary>
public sealed record StickFacts(string Root, string Label, TargetFileSystem FileSystem, long TotalBytes, long FreeBytes, uint? Serial);

/// <summary>Reads the volume facts of a root. Throws an <see cref="IOException"/> in Portuguese when the drive is not ready.</summary>
public interface IVolumeReader
{
    StickFacts Read(string root);
}
