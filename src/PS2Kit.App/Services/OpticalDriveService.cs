using PS2Kit.Core.Games;

namespace PS2Kit.App.Services;

/// <summary>The CD/DVD readers of this computer (faked in tests, which never look at the real ones). Only reads.</summary>
public interface IOpticalDriveService
{
    IReadOnlyList<OpticalDrive> List();
}

/// <summary>The real readers, through Windows.</summary>
public sealed class OpticalDriveService : IOpticalDriveService
{
    public IReadOnlyList<OpticalDrive> List() => OpticalDrives.List();
}

/// <summary>No readers at all: what a screen gets when nobody hands it a list.</summary>
internal sealed class NoOpticalDrives : IOpticalDriveService
{
    public IReadOnlyList<OpticalDrive> List() => [];
}
