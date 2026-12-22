namespace PS2Kit.Core.Packages;

/// <summary>
/// The standard CRC-32 (zip, 7z: polynomial 0xEDB88320, reflected, start and end inverted). Not <c>UsbaCrc32</c>, which is
/// OPL's own variant. Eight bytes per step (slicing by 8), so checking a DVD costs little next to decompressing it.
/// </summary>
public struct Crc32
{
    private static readonly uint[] Table = MakeTable();
    private uint _state;

    public Crc32() => _state = 0xFFFFFFFFu;

    public readonly uint Value => ~_state;

    /// <summary>The CRC-32 of a whole block of bytes.</summary>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var crc = new Crc32();
        crc.Append(data);
        return crc.Value;
    }

    /// <summary>The CRC-32 of a stream, read from where it is to its end.</summary>
    public static uint Compute(Stream stream)
    {
        var crc = new Crc32();
        var buffer = new byte[81920];
        int got;
        while ((got = stream.Read(buffer, 0, buffer.Length)) > 0) crc.Append(buffer.AsSpan(0, got));
        return crc.Value;
    }

    public void Append(ReadOnlySpan<byte> data)
    {
        uint c = _state;
        var t = Table;
        while (data.Length >= 8)
        {
            uint a = c ^ (uint)(data[0] | data[1] << 8 | data[2] << 16 | data[3] << 24);
            uint b = (uint)(data[4] | data[5] << 8 | data[6] << 16 | data[7] << 24);
            c = t[7 * 256 + (a & 0xFF)] ^ t[6 * 256 + ((a >> 8) & 0xFF)] ^ t[5 * 256 + ((a >> 16) & 0xFF)] ^ t[4 * 256 + (a >> 24)]
              ^ t[3 * 256 + (b & 0xFF)] ^ t[2 * 256 + ((b >> 8) & 0xFF)] ^ t[1 * 256 + ((b >> 16) & 0xFF)] ^ t[b >> 24];
            data = data[8..];
        }
        foreach (var x in data) c = t[(c ^ x) & 0xFF] ^ (c >> 8);
        _state = c;
    }

    private static uint[] MakeTable()
    {
        var t = new uint[8 * 256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        for (int i = 0; i < 256; i++)
            for (int s = 1; s < 8; s++)
                t[s * 256 + i] = t[(s - 1) * 256 + i] >> 8 ^ t[t[(s - 1) * 256 + i] & 0xFF];
        return t;
    }
}
