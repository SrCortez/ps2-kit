using System.Text;

namespace PS2Kit.Core.GameConfig;

/// <summary>
/// An OPL per-game <c>.cfg</c> file: an ordered list of <c>key=value</c> pairs. Reads and writes the way OPL does
/// (LF or CRLF in, CRLF out, no BOM, comments/blank/malformed lines dropped, unknown keys kept in order,
/// keys cut to 31 characters and values to 255 UTF-8 bytes, keys compared exactly like <c>strcmp</c>).
/// </summary>
public sealed class OplCfgFile
{
    internal const int MaxKeyLength = 31;
    internal const int MaxValueBytes = 255;

    private readonly List<KeyValuePair<string, string>> _entries = [];

    public IReadOnlyList<KeyValuePair<string, string>> Entries => _entries;

    public bool IsEmpty => _entries.Count == 0;

    public static OplCfgFile Parse(byte[] bytes)
    {
        var file = new OplCfgFile();
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        var text = Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.EndsWith('\r') ? raw[..^1] : raw;
            line = line.TrimStart(' ', '\t');
            if (line.Length == 0 || line[0] == '#') continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var value = CutValue(line[(eq + 1)..]);
            if (value.Length == 0) continue; // OPL never writes empty values
            file.Put(CutKey(line[..eq]), value);
        }
        return file;
    }

    public byte[] ToBytes()
    {
        var sb = new StringBuilder();
        foreach (var e in _entries) sb.Append(e.Key).Append('=').Append(e.Value).Append("\r\n");
        return new UTF8Encoding(false).GetBytes(sb.ToString());
    }

    public string? Get(string key)
    {
        var i = IndexOf(key);
        return i < 0 ? null : _entries[i].Value;
    }

    /// <summary>Like C <c>atoi</c>: missing or not a number gives 0.</summary>
    public int GetInt(string key)
    {
        var s = Get(key);
        if (s is null) return 0;
        var i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++;
        var neg = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) neg = s[i++] == '-';
        long n = 0;
        while (i < s.Length && s[i] is >= '0' and <= '9')
        {
            n = n * 10 + (s[i++] - '0');
            if (n > int.MaxValue) { n = int.MaxValue; break; }
        }
        return (int)(neg ? -n : n);
    }

    /// <summary>Sets a key; null or empty removes it. A new key goes to the end, an existing one stays in place.</summary>
    public void Set(string key, string? value)
    {
        if (string.IsNullOrEmpty(value)) { Remove(key); return; }
        var v = CutValue(value);
        if (v.Length == 0) { Remove(key); return; }
        Put(CutKey(key), v);
    }

    /// <summary>Sets a number in decimal; 0 removes the key.</summary>
    public void SetInt(string key, int value) =>
        Set(key, value == 0 ? null : value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Remove(string key)
    {
        var i = IndexOf(CutKey(key));
        if (i >= 0) _entries.RemoveAt(i);
    }

    private void Put(string key, string value)
    {
        var i = IndexOf(key);
        if (i >= 0) _entries[i] = new(key, value);
        else _entries.Add(new(key, value));
    }

    private int IndexOf(string key) => _entries.FindIndex(e => string.Equals(e.Key, key, StringComparison.Ordinal));

    private static string CutKey(string key) => key.Length <= MaxKeyLength ? key : CutChars(key, MaxKeyLength);

    private static string CutChars(string s, int max)
    {
        var n = max;
        if (char.IsHighSurrogate(s[n - 1])) n--; // do not split a surrogate pair
        return s[..n];
    }

    private static string CutValue(string value)
    {
        if (Encoding.UTF8.GetByteCount(value) <= MaxValueBytes) return value;
        var sb = new StringBuilder();
        var bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var n = rune.Utf8SequenceLength;
            if (bytes + n > MaxValueBytes) break;
            sb.Append(rune.ToString());
            bytes += n;
        }
        return sb.ToString();
    }
}
