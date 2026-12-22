using System.Buffers.Binary;
using System.Text.RegularExpressions;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.MemoryCards;

/// <summary>
/// A PS2 memory card image <b>without ECC</b>, opened and checked once: the superblock, the FAT, the root and every save,
/// noting the owner of each cluster. Opening never changes <see cref="Image"/>. A problem in the superblock, the FAT or the
/// root refuses the whole card; a problem in one save marks only that save as damaged (and the card as read-only).
/// Cluster numbers are relative to <see cref="McLayout.AllocOffset"/> unless the name says absolute.
/// </summary>
internal sealed partial class McCard
{
    public const long MaxFileBytes = 69_206_016;   // 64 MB with ECC
    public const int Ps1Bytes = 131_072;
    private const uint LastInChain = 0xFFFFFFFF, BadCluster = 0xFFFFFFFD, InUse = 0x80000000;
    private const int ClusterSize = McLayout.ClusterSize;
    private const int Root = 0, Unowned = -1;

    /// <summary>An entry of the root and what it owns. Saves are the folders; a file in the root is kept but not listed.</summary>
    private sealed class Node(McEntry entry, int rootIndex)
    {
        public McEntry Entry { get; } = entry;
        public int RootIndex { get; } = rootIndex;
        public List<int> Clusters { get; } = [];
        public List<(McEntry Entry, List<int> Clusters)> Files { get; } = [];
        public bool Damaged { get; set; }
        public bool HasFolders { get; set; }
    }

    private readonly int[] _fat;
    private readonly int[] _owner;
    private readonly List<Node> _nodes = [];
    private readonly List<int> _rootClusters = [];

    public byte[] Image { get; }
    public McLayout Layout { get; }
    public int SizeMb => Layout.Clusters / 1024;
    public IReadOnlyList<McSave> Saves { get; }
    public bool IsInterrupted { get; }
    public bool HasDamage => _nodes.Any(n => n.Damaged);
    public IReadOnlyList<int> RootClusters => _rootClusters;

    /// <summary>Number of entries of the root, as its "." says.</summary>
    public int RootLength { get; }

    /// <summary>Opens an image without ECC. Throws <see cref="MemoryCardException"/>; never changes the bytes.</summary>
    public static McCard Open(byte[] image)
    {
        if (image.Length == Ps1Bytes) throw new MemoryCardException(MemoryCardProblem.Ps1Card, "128 KB: a PS1 card");
        if (image.Length > MaxFileBytes) throw new MemoryCardException(MemoryCardProblem.UnsupportedSize, $"{image.Length} bytes");
        var layout = McLayout.Read(image);
        if (image.Length != (long)layout.Clusters * ClusterSize)
            throw new MemoryCardException(MemoryCardProblem.SizeMismatch, $"{image.Length} bytes for {layout.Clusters} clusters");
        return new McCard(image, layout);
    }

    private McCard(byte[] image, McLayout layout)
    {
        Image = image;
        Layout = layout;

        // The FAT clusters, through the indirect FAT: only the ones needed, all before alloc_offset, none repeated.
        _fat = new int[layout.FatClusters];
        var seen = new HashSet<int>(layout.IndirectClusters);
        for (int i = 0; i < _fat.Length; i++)
        {
            var at = layout.IndirectClusters[i / McLayout.FatEntriesPerCluster] * ClusterSize + i % McLayout.FatEntriesPerCluster * 4;
            var c = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(at));
            if (c < 1 || c >= layout.AllocOffset || !seen.Add((int)c)) throw Damaged("FAT cluster");
            _fat[i] = (int)c;
        }

        var backup = layout.BackupBlock2 * McLayout.PagesPerBlock * McLayout.PageSize;
        IsInterrupted = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(backup)) != LastInChain
            || BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(backup + McLayout.PageSize)) != LastInChain;

        _owner = new int[layout.AllocEnd];
        Array.Fill(_owner, Unowned);

        var dot = McEntry.Read(ClusterSpan(0));
        if (!dot.IsFolder || dot.Length < 2 || dot.Length > 2L * layout.AllocEnd) throw Damaged("root \".\"");
        RootLength = (int)dot.Length;
        if (!Claim(0, Root, (RootLength + 1) / 2, _rootClusters)) throw Damaged("root chain");
        if (!EntryAt(_rootClusters, 1).IsFolder) throw Damaged("root \"..\"");

        for (int i = 2; i < RootLength; i++)
        {
            var e = EntryAt(_rootClusters, i);
            if (!e.IsAlive) continue;
            var node = new Node(e, i);
            _nodes.Add(node);
            var id = _nodes.Count;
            if (e.IsFolder) Walk(node, id);
            else if (e.IsFile) ClaimFile(node, id, e, keep: false);
            else node.Damaged = true;
        }
        foreach (var same in _nodes.Where(n => n.Entry.IsFolder).GroupBy(n => n.Entry.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var n in same) n.Damaged = true;

        Saves = _nodes.Where(n => n.Entry.IsFolder).Select(ToSave).ToList();
    }

    private static MemoryCardException Damaged(string detail) => new(MemoryCardProblem.CardDamaged, detail);

    /// <summary>The save folder and everything under it, with an explicit stack (no recursion).</summary>
    private void Walk(Node node, int id)
    {
        var stack = new Stack<(McEntry Folder, bool Top)>();
        stack.Push((node.Entry, true));
        while (stack.Count > 0)
        {
            var (folder, top) = stack.Pop();
            if (folder.Length < 2 || folder.Length > 2L * Layout.AllocEnd) { node.Damaged = true; continue; }
            var clusters = new List<int>();
            var ok = Claim(folder.Cluster, id, (int)((folder.Length + 1) / 2), clusters);
            node.Clusters.AddRange(clusters);
            if (!ok) { node.Damaged = true; continue; }
            if (!EntryAt(clusters, 0).IsFolder || !EntryAt(clusters, 1).IsFolder) { node.Damaged = true; continue; }
            for (int j = 2; j < folder.Length; j++)
            {
                var e = EntryAt(clusters, j);
                if (!e.IsAlive) continue;
                if (e.IsFile) ClaimFile(node, id, e, keep: top);
                else if (e.IsFolder) { node.HasFolders = true; stack.Push((e, false)); }
                else node.Damaged = true;
            }
        }
    }

    private void ClaimFile(Node node, int id, McEntry file, bool keep)
    {
        var clusters = new List<int>();
        if (file.Length > 0)
        {
            // Checked before anything is reserved: a length bigger than the card is damage, never an allocation.
            if (file.Length > Image.Length) { node.Damaged = true; return; }
            var ok = Claim(file.Cluster, id, (int)((file.Length + ClusterSize - 1) / ClusterSize), clusters);
            node.Clusters.AddRange(clusters);
            if (!ok) { node.Damaged = true; return; }
        }
        // An empty file follows nothing, whatever its cluster field says (some tools write 0 there, and 0 is the root).
        if (keep) node.Files.Add((file, clusters));
    }

    /// <summary>
    /// Follows a chain from <paramref name="first"/>, taking every cluster for <paramref name="id"/>. False when a cluster is out
    /// of range, free, bad or already owned (a cycle, or two chains on one cluster: the other owner is damaged too), or when the
    /// chain is shorter than <paramref name="needed"/>. A longer chain is accepted and kept.
    /// </summary>
    private bool Claim(uint first, int id, int needed, List<int> into)
    {
        long c = first;
        while (true)
        {
            if (c < 0 || c >= Layout.AllocEnd) return false;
            var v = Fat((int)c);
            if ((v & InUse) == 0 || v == BadCluster) return false;
            var other = _owner[c];
            if (other != Unowned)
            {
                if (other != id && other > Root) _nodes[other - 1].Damaged = true;
                return false;
            }
            _owner[c] = id;
            into.Add((int)c);
            if (v == LastInChain) return into.Count >= needed;
            c = v & ~InUse;
        }
    }

    /// <summary>The FAT entry of a relative cluster (below <see cref="McLayout.AllocEnd"/>).</summary>
    public uint Fat(int cluster) =>
        BinaryPrimitives.ReadUInt32LittleEndian(Image.AsSpan(_fat[cluster / McLayout.FatEntriesPerCluster] * ClusterSize
            + cluster % McLayout.FatEntriesPerCluster * 4));

    /// <summary>Absolute byte offset of the FAT entry of a relative cluster.</summary>
    public int FatOffset(int cluster) =>
        _fat[cluster / McLayout.FatEntriesPerCluster] * ClusterSize + cluster % McLayout.FatEntriesPerCluster * 4;

    /// <summary>-1 free or lost, 0 the root, n the n-th entry of the root (a save or a file).</summary>
    public int Owner(int cluster) => cluster >= 0 && cluster < _owner.Length ? _owner[cluster] : Unowned;

    /// <summary>Byte offset of a relative cluster in the image.</summary>
    public int ClusterOffset(int cluster) => (Layout.AllocOffset + cluster) * ClusterSize;

    private ReadOnlySpan<byte> ClusterSpan(int cluster) => Image.AsSpan(ClusterOffset(cluster), ClusterSize);

    private McEntry EntryAt(List<int> clusters, int index) =>
        McEntry.Read(Image.AsSpan(ClusterOffset(clusters[index / 2]) + index % 2 * McEntry.Size, McEntry.Size));

    /// <summary>Free clusters the console would use: below <see cref="McLayout.UsableEnd"/>, out of bad blocks, free in the FAT and owned by nobody.</summary>
    public int FreeClusters
    {
        get
        {
            int n = 0;
            for (int c = 0; c < Layout.UsableEnd; c++)
                if (IsFree(c)) n++;
            return n;
        }
    }

    public bool IsFree(int cluster) =>
        cluster < Layout.UsableEnd && _owner[cluster] == Unowned && (Fat(cluster) & InUse) == 0 && !Layout.IsBadCluster(cluster);

    /// <summary>An entry of the root that is not a folder (a loose file) has this name.</summary>
    public bool HasLooseFile(string name) => _nodes.Any(n => !n.Entry.IsFolder && n.Entry.Name == name);

    /// <summary>Owner id of the save folder <paramref name="folder"/>; 0 when there is none.</summary>
    public int IdOf(string folder)
    {
        for (int i = 0; i < _nodes.Count; i++)
            if (_nodes[i].Entry.IsFolder && _nodes[i].Entry.Name == folder) return i + 1;
        return 0;
    }

    /// <summary>Position of the save in the root; -1 when there is none.</summary>
    public int RootIndexOf(string folder) => IdOf(folder) is > 0 and var id ? _nodes[id - 1].RootIndex : -1;

    /// <summary>Byte offset of the entry <paramref name="index"/> of the root.</summary>
    public int RootEntryOffset(int index) => ClusterOffset(_rootClusters[index / 2]) + index % 2 * McEntry.Size;

    /// <summary>Every cluster of the save (its folders and files), in the order they were met.</summary>
    public IReadOnlyList<int> ClustersOf(string folder) => IdOf(folder) is > 0 and var id ? _nodes[id - 1].Clusters : [];

    /// <summary>Absolute clusters whose content means something: superblock, indirect FAT, FAT and every owned cluster.</summary>
    public IReadOnlyCollection<int> UsedClusters
    {
        get
        {
            var used = new HashSet<int> { 0 };
            used.UnionWith(Layout.IndirectClusters);
            used.UnionWith(_fat);
            for (int c = 0; c < _owner.Length; c++)
                if (_owner[c] != Unowned) used.Add(Layout.AllocOffset + c);
            return used;
        }
    }

    /// <summary>The whole save. Throws <see cref="MemoryCardProblem.SaveDamaged"/> or <see cref="MemoryCardProblem.SaveHasFolders"/>.</summary>
    public McSaveData ReadSave(string folder)
    {
        var id = IdOf(folder);
        if (id == 0 || _nodes[id - 1].Damaged) throw new MemoryCardException(MemoryCardProblem.SaveDamaged, folder);
        var node = _nodes[id - 1];
        if (node.HasFolders) throw new MemoryCardException(MemoryCardProblem.SaveHasFolders, folder);
        var files = node.Files.Select(f => new McFile(f.Entry.Name, f.Entry.Mode, f.Entry.Created, f.Entry.Modified,
            f.Entry.Attributes, ReadData(f.Clusters, f.Entry.Length))).ToList();
        var e = node.Entry;
        return new McSaveData(e.Name, e.Mode, e.Created, e.Modified, e.Attributes, files);
    }

    private byte[] ReadData(List<int> clusters, uint length)
    {
        var data = new byte[length];
        for (int i = 0, done = 0; done < data.Length; i++)
        {
            var n = Math.Min(ClusterSize, data.Length - done);
            Image.AsSpan(ClusterOffset(clusters[i]), n).CopyTo(data.AsSpan(done));
            done += n;
        }
        return data;
    }

    [GeneratedRegex(@"^[A-Z]{4}-\d{5}", RegexOptions.CultureInvariant)]
    private static partial Regex CodeInFolder();

    private McSave ToSave(Node n)
    {
        string? title = null;
        if (!n.Damaged && n.Files.FirstOrDefault(f => string.Equals(f.Entry.Name, "icon.sys", StringComparison.OrdinalIgnoreCase)) is { Entry: not null } icon)
            title = IconSys.Title(ReadData(icon.Clusters, icon.Entry.Length));
        GameCode? code = null;
        var name = n.Entry.Name;
        if (name.Length >= 12 && CodeInFolder().IsMatch(name[2..]) && GameCode.TryParse(name.Substring(2, 10), out var c)) code = c;
        return new McSave(name, title, code, n.Clusters.Count, McDate.Read(n.Entry.Modified), n.Files.Count, n.Damaged, n.HasFolders);
    }
}
