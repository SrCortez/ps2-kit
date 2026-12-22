using PS2Kit.App.Elevation;
using PS2Kit.App.Services;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Capacity;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>Disks that do not exist. Nothing here looks at the disks of this PC.</summary>
public static class FakeFormat
{
    public const long Gib = 1024L * 1024 * 1024;

    public static VolumeInfo Volume(string? root, string label = "PS2", string fs = "FAT32", long size = 14 * Gib, long free = 10 * Gib) =>
        new(root, label, fs, size, free) { AccessPaths = root is null ? [] : [root] };

    public static DiskInfo Disk(int number = 4, string model = "Cruzer Blade", int bus = 7, long size = 15 * Gib,
        string serial = "S-4", string? layout = "MBR:11112222", params VolumeInfo[] volumes) =>
        new(number, model, serial, "ID-" + number, bus, size, false, false, false, 512, volumes)
        {
            VolumesComplete = true,
            LayoutId = layout,
        };

    public static DiskInfo Internal() => Disk(0, "SSD Interno", bus: 17, size: 480 * Gib, serial: "S-0", volumes: Volume(@"C:\", "Windows", "NTFS", 470 * Gib, 100 * Gib));

    public static FormatViewModel Screen(FakeDialogs dialogs, FakeDiskCatalog? catalog = null, FakeFormatClient? client = null,
        FakeCapacity? capacity = null, Func<string, DriveType>? driveType = null, Func<ProtectedPaths>? paths = null,
        Func<CancellationToken, Task>? minute = null, PendingFeatures? pending = null) =>
        new(catalog ?? new FakeDiskCatalog(), paths ?? (() => new ProtectedPaths([@"C:\"])), driveType ?? (_ => DriveType.Removable),
            client ?? new FakeFormatClient(), (capacity ?? new FakeCapacity()).RunAsync, dialogs, minute,
            // The goal still hidden stays off the screens of the older tests, whatever the build.
            pending ?? new PendingFeatures(MemoryCardWrites: true, InternalHdd: false));
}

public sealed class FakeDiskCatalog(params DiskInfo[] disks) : IDiskCatalog
{
    public DiskInfo[] Disks { get; set; } = disks;

    /// <summary>Replaces the reading, to make it slow or fail.</summary>
    public Func<IReadOnlyList<DiskInfo>>? OnList { get; set; }
    public int? LastThread { get; private set; }
    public int Reads { get; private set; }

    public IReadOnlyList<DiskInfo> List()
    {
        Reads++;
        LastThread = Environment.CurrentManagedThreadId;
        return OnList?.Invoke() ?? Disks;
    }
}

/// <summary>Waits for <see cref="Finish"/> when <see cref="Gate"/> is set; otherwise answers <see cref="Outcome"/> at once.</summary>
public sealed class FakeFormatClient : IFormatClient
{
    public List<(DiskIdentity Disk, ProfileId Profile)> Requests { get; } = [];
    /// <summary>The mark of block 0 that each request allows to erase (null: none), in the same order.</summary>
    public List<string?> EraseApaMarks { get; } = [];
    public FormatOutcome Outcome { get; set; } = Ready(@"G:\");
    public Exception? Error { get; set; }
    public Action? OnDone { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public IProgress<FormatProgress>? Progress { get; private set; }
    public CancellationToken Token { get; private set; }

    public static FormatOutcome.Ready Ready(string root, string fs = "exFAT", int cluster = 32768, string? id = "MBR:AAAABBBB") =>
        new(new ActualLayout(true, 1, 0x07, false, 1_048_576, fs, cluster, "PS2", root), id);

    public async Task<FormatOutcome> RunAsync(
        DiskIdentity disk, ProfileId profile, IProgress<FormatProgress> progress, CancellationToken ct, string? eraseApaMark = null)
    {
        Requests.Add((disk, profile));
        EraseApaMarks.Add(eraseApaMark);
        Progress = progress;
        Token = ct;
        if (Gate is { } gate) await gate.Task;
        OnDone?.Invoke();
        return Error is null ? Outcome : throw Error;
    }
}

public sealed class FakeCapacity
{
    public List<string> Roots { get; } = [];
    public CapacityResult Result { get; set; } = new(true, 14 * FakeFormat.Gib, 14 * FakeFormat.Gib, false);
    public Exception? Error { get; set; }
    public TaskCompletionSource? Gate { get; set; }
    public IProgress<CapacityProgress>? Progress { get; private set; }
    public CancellationToken Token { get; private set; }

    public async Task<CapacityResult> RunAsync(string root, IProgress<CapacityProgress> progress, CancellationToken ct)
    {
        Roots.Add(root);
        Progress = progress;
        Token = ct;
        if (Gate is { } gate) await gate.Task;
        return Error is null ? Result : throw Error;
    }
}
