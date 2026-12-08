namespace PS2Kit.Core.Disks;

public interface IDiskCatalog
{
    /// <summary>
    /// Every disk that could be described, eligible or not (see <see cref="DiskPolicy"/>). One whose partitions could not be
    /// read comes marked (<see cref="DiskInfo.PartitionsUnread"/>); one that lacks something essential is left out.
    /// </summary>
    /// <exception cref="IOException">Windows could not list the disks at all.</exception>
    IReadOnlyList<DiskInfo> List();
}
