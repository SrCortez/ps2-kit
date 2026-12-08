using System.Buffers.Binary;
using System.Text;

namespace PS2Kit.Core.Tests.TestIso;

/// <summary>Builds a minimal, structurally valid ISO9660 image for tests.</summary>
public sealed class TestIsoBuilder
{
    private const int SectorSize = 2048;
    private const int FirstDirectorySector = 20;
    private const int FirstFileSector = 260; // keeps sectors 256-257 (UDF anchor) free

    private readonly Dictionary<string, List<(string Name, byte[] Data)>> _files =
        new(StringComparer.OrdinalIgnoreCase) { [""] = new() };
    private bool _garbageUdf;

    public TestIsoBuilder AddRootFile(string name, byte[] data) => AddFile("", name, data);

    public TestIsoBuilder AddFile(string dirPath, string name, byte[] data)
    {
        dirPath = dirPath.Trim('\\');
        string acc = "";
        foreach (var part in dirPath.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            acc = acc.Length == 0 ? part : acc + "\\" + part;
            if (!_files.ContainsKey(acc)) _files[acc] = new();
        }
        _files[acc].Add((name, data));
        return this;
    }

    public TestIsoBuilder WithGarbageUdf()
    {
        _garbageUdf = true;
        return this;
    }

    public string Build(string dir)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".iso");

        // Directories in breadth-first order (root first), one sector each.
        var dirs = _files.Keys.OrderBy(d => d.Length == 0 ? 0 : d.Count(c => c == '\\') + 1)
                              .ThenBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
        var dirLba = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < dirs.Count; i++) dirLba[dirs[i]] = FirstDirectorySector + i;

        // File extents.
        var fileLba = new Dictionary<(string, string), int>();
        int next = FirstFileSector;
        foreach (var d in dirs)
            foreach (var f in _files[d])
            {
                fileLba[(d, f.Name)] = next;
                next += Math.Max(1, (f.Data.Length + SectorSize - 1) / SectorSize);
            }
        int totalSectors = next;

        var image = new byte[(long)totalSectors * SectorSize];

        // Path tables (L at 18, M at 19): every directory, root first.
        var pathL = new List<byte>();
        var pathM = new List<byte>();
        for (int i = 0; i < dirs.Count; i++)
        {
            string d = dirs[i];
            string id = d.Length == 0 ? "\0" : d[(d.LastIndexOf('\\') + 1)..];
            int parentNo = d.Length == 0 ? 1 : dirs.FindIndex(x => string.Equals(x, ParentOf(d), StringComparison.OrdinalIgnoreCase)) + 1;
            var idBytes = Encoding.ASCII.GetBytes(id);
            foreach (var (list, le) in new[] { (pathL, true), (pathM, false) })
            {
                var rec = new byte[8 + idBytes.Length + (idBytes.Length % 2)];
                rec[0] = (byte)idBytes.Length;
                if (le)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(rec.AsSpan(2), dirLba[d]);
                    BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(6), (ushort)parentNo);
                }
                else
                {
                    BinaryPrimitives.WriteInt32BigEndian(rec.AsSpan(2), dirLba[d]);
                    BinaryPrimitives.WriteUInt16BigEndian(rec.AsSpan(6), (ushort)parentNo);
                }
                idBytes.CopyTo(rec, 8);
                list.AddRange(rec);
            }
        }
        pathL.ToArray().CopyTo(image, 18 * SectorSize);
        pathM.ToArray().CopyTo(image, 19 * SectorSize);

        // Directory sectors.
        foreach (var d in dirs)
        {
            var sector = new List<byte>();
            sector.AddRange(DirRecord(new byte[] { 0 }, dirLba[d], SectorSize, true));
            sector.AddRange(DirRecord(new byte[] { 1 }, dirLba[ParentOf(d)], SectorSize, true));
            foreach (var sub in dirs.Where(x => x.Length > 0 && ParentOf(x) == d))
                sector.AddRange(DirRecord(Encoding.ASCII.GetBytes(sub[(sub.LastIndexOf('\\') + 1)..]), dirLba[sub], SectorSize, true));
            foreach (var f in _files[d])
                sector.AddRange(DirRecord(Encoding.ASCII.GetBytes(f.Name + ";1"), fileLba[(d, f.Name)], f.Data.Length, false));
            if (sector.Count > SectorSize) throw new InvalidOperationException("Directory too large for test builder.");
            sector.CopyTo(image, dirLba[d] * SectorSize);
        }

        // File data.
        foreach (var d in dirs)
            foreach (var f in _files[d])
                f.Data.CopyTo(image, fileLba[(d, f.Name)] * SectorSize);

        if (_garbageUdf)
        {
            for (int i = 256 * SectorSize; i < 258 * SectorSize; i++) image[i] = (byte)(0xA5 ^ i);
        }

        // Primary Volume Descriptor (sector 16) and terminator (sector 17).
        var pvd = image.AsSpan(16 * SectorSize, SectorSize);
        pvd[0] = 1;
        "CD001"u8.CopyTo(pvd[1..]);
        pvd[6] = 1;
        pvd.Slice(8, 64).Fill((byte)' ');
        pvd.Slice(40, 32).Fill((byte)' ');
        "TESTVOL"u8.CopyTo(pvd[40..]);
        BothEndian32(pvd[80..], totalSectors);
        BothEndian16(pvd[120..], 1);
        BothEndian16(pvd[124..], 1);
        BothEndian16(pvd[128..], SectorSize);
        BothEndian32(pvd[132..], pathL.Count);
        BinaryPrimitives.WriteInt32LittleEndian(pvd[140..], 18);
        BinaryPrimitives.WriteInt32BigEndian(pvd[148..], 19);
        DirRecord(new byte[] { 0 }, dirLba[""], SectorSize, true).CopyTo(pvd[156..]);
        pvd[881] = 1;

        var term = image.AsSpan(17 * SectorSize, SectorSize);
        term[0] = 255;
        "CD001"u8.CopyTo(term[1..]);
        term[6] = 1;

        File.WriteAllBytes(path, image);
        return path;
    }

    private static string ParentOf(string d) => d.Contains('\\') ? d[..d.LastIndexOf('\\')] : "";

    private static byte[] DirRecord(byte[] id, int lba, int size, bool isDir)
    {
        int len = 33 + id.Length;
        if (len % 2 != 0) len++;
        var r = new byte[len];
        r[0] = (byte)len;
        BothEndian32(r.AsSpan(2), lba);
        BothEndian32(r.AsSpan(10), size);
        r[25] = (byte)(isDir ? 2 : 0);
        BothEndian16(r.AsSpan(28), 1);
        r[32] = (byte)id.Length;
        id.CopyTo(r, 33);
        return r;
    }

    private static void BothEndian32(Span<byte> s, int v)
    {
        BinaryPrimitives.WriteInt32LittleEndian(s, v);
        BinaryPrimitives.WriteInt32BigEndian(s[4..], v);
    }

    private static void BothEndian16(Span<byte> s, int v)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)v);
        BinaryPrimitives.WriteUInt16BigEndian(s[2..], (ushort)v);
    }
}
