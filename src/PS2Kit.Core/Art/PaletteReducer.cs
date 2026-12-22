namespace PS2Kit.Core.Art;

/// <summary>A picture of up to 256 colours.</summary>
/// <param name="Palette">BGRA colours (4 bytes each), not premultiplied.</param>
/// <param name="Indices">One byte per point, line after line, with no padding.</param>
public sealed record IndexedImage(byte[] Palette, byte[] Indices)
{
    public int ColorCount => Palette.Length / 4;
}

/// <summary>
/// Takes a full-colour picture to 256 colours by median cut, keeping soft transparency (the WPF conversion turns
/// transparency into yes or no). Only arithmetic on bytes: no image library.
/// <para>Ready and tested, but the program does not use it yet: whether art must be written in 256 colours waits for the
/// measurement on the console (docs/artes-no-padrao.md, task 10 of the stage 4 plan).</para>
/// </summary>
public static class PaletteReducer
{
    /// <summary>
    /// Median cut over B, G, R and A, without dithering (logos and icons have flat areas, and dithering dirties the edges).
    /// Every fully transparent point becomes one colour, 0,0,0,0. Deterministic: the same input gives the same output.
    /// </summary>
    /// <param name="bgra">4 bytes per point, not premultiplied. Not changed.</param>
    public static IndexedImage Reduce(ReadOnlySpan<byte> bgra, int maxColors = 256)
    {
        if (bgra.Length % 4 != 0) throw new ArgumentException(Texts.PaletteReducer_Reduce, nameof(bgra));
        if (maxColors is < 1 or > 256) throw new ArgumentException(Texts.PaletteReducer_Reduce2, nameof(maxColors));

        int points = bgra.Length / 4;
        var colours = new uint[points];
        var counts = new Dictionary<uint, int>();
        for (int i = 0; i < points; i++)
        {
            uint c = bgra[i * 4 + 3] == 0 ? 0u : BitConverter.ToUInt32(bgra.Slice(i * 4, 4));
            colours[i] = c;
            counts[c] = counts.GetValueOrDefault(c) + 1;
        }

        // Sorted by value, so that the result does not depend on the order the dictionary keeps.
        var entries = counts.Select(p => (Colour: p.Key, Count: p.Value)).OrderBy(e => e.Colour).ToArray();
        var palette = new List<uint>();
        var indexOf = new Dictionary<uint, byte>(entries.Length);
        if (entries.Length <= maxColors)
        {
            foreach (var (colour, _) in entries)
            {
                indexOf[colour] = (byte)palette.Count;
                palette.Add(colour);
            }
        }
        else
        {
            // The transparent colour keeps a place of its own: averaging it with others would tint the transparency.
            var opaque = entries.Where(e => e.Colour != 0u).ToArray();
            if (opaque.Length < entries.Length)
            {
                indexOf[0u] = 0;
                palette.Add(0u);
            }
            foreach (var (start, end) in Cut(opaque, maxColors - palette.Count))
            {
                var index = (byte)palette.Count;
                palette.Add(Average(opaque.AsSpan(start, end - start)));
                for (int i = start; i < end; i++) indexOf[opaque[i].Colour] = index;
            }
        }

        var indices = new byte[points];
        for (int i = 0; i < points; i++) indices[i] = indexOf[colours[i]];
        var bytes = new byte[palette.Count * 4];
        for (int i = 0; i < palette.Count; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), palette[i]);
        return new IndexedImage(bytes, indices);
    }

    private static byte Channel(uint colour, int channel) => (byte)(colour >> (channel * 8));

    /// <summary>
    /// Splits <paramref name="entries"/> into up to <paramref name="boxes"/> ranges. Each turn takes the box with the widest
    /// channel times the square root of its points, sorts it by that channel and cuts it where half of the points are.
    /// </summary>
    private static List<(int Start, int End)> Cut((uint Colour, int Count)[] entries, int boxes)
    {
        var list = new List<(int Start, int End)> { (0, entries.Length) };
        while (list.Count < boxes)
        {
            int best = -1, bestChannel = 0;
            double bestScore = -1;
            for (int b = 0; b < list.Count; b++)
            {
                var (start, end) = list[b];
                if (end - start < 2) continue;
                var (channel, range) = WidestChannel(entries.AsSpan(start, end - start));
                long points = 0;
                for (int i = start; i < end; i++) points += entries[i].Count;
                double score = range * Math.Sqrt(points);
                if (score > bestScore) { best = b; bestChannel = channel; bestScore = score; }
            }
            if (best < 0) break;   // every box has one colour left

            var (s, e) = list[best];
            Array.Sort(entries, s, e - s, Comparer<(uint Colour, int Count)>.Create((x, y) =>
            {
                int byChannel = Channel(x.Colour, bestChannel).CompareTo(Channel(y.Colour, bestChannel));
                return byChannel != 0 ? byChannel : x.Colour.CompareTo(y.Colour);
            }));
            long total = 0, sum = 0;
            for (int i = s; i < e; i++) total += entries[i].Count;
            int cut = s + 1;
            for (int i = s; i < e - 1; i++)
            {
                sum += entries[i].Count;
                cut = i + 1;
                if (sum * 2 >= total) break;
            }
            list[best] = (s, cut);
            list.Add((cut, e));
        }
        return list;
    }

    private static (int Channel, int Range) WidestChannel(ReadOnlySpan<(uint Colour, int Count)> box)
    {
        int bestChannel = 0, bestRange = -1;
        for (int channel = 0; channel < 4; channel++)
        {
            int min = 255, max = 0;
            foreach (var (colour, _) in box)
            {
                int v = Channel(colour, channel);
                if (v < min) min = v;
                if (v > max) max = v;
            }
            if (max - min > bestRange) { bestChannel = channel; bestRange = max - min; }
        }
        return (bestChannel, bestRange);
    }

    /// <summary>The mean of the box's colours, each counted as many times as it appears.</summary>
    private static uint Average(ReadOnlySpan<(uint Colour, int Count)> box)
    {
        Span<long> sums = stackalloc long[4];
        long points = 0;
        foreach (var (colour, count) in box)
        {
            for (int channel = 0; channel < 4; channel++) sums[channel] += (long)Channel(colour, channel) * count;
            points += count;
        }
        uint result = 0;
        for (int channel = 0; channel < 4; channel++)
            result |= (uint)((sums[channel] + points / 2) / points) << (channel * 8);
        return result;
    }
}
