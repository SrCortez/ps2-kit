using System.Globalization;
using System.Text;

namespace PS2Kit.Core.Snes;

/// <summary>
/// The settings of the emulator on the stick, <c>snes9x\ps2.cfg</c> (<c>key=value</c>, <c>#</c> starts a comment), with the keys
/// and values of the port's <c>ps2/ps2_config.cpp</c> (read on 16/12/2026). Lines it does not know (<c>recent_rom=</c>,
/// <c>last_dir=</c>, comments) are kept as they are. A value out of range in the file counts as the port's default; one out of
/// range set here is refused. Whether the PS2 reads the file from this place is <b>not confirmed on a PS2</b>.
/// </summary>
public sealed class Snes9xConfig
{
    public const string RelativePath = @"snes9x\ps2.cfg";
    private const long MaxBytes = 64 * 1024;

    // Latin-1 gives every byte back as it came: what the emulator wrote in a line this program does not know is never changed.
    private static readonly Encoding Bytes = Encoding.Latin1;
    private const string Bom = "\u00EF\u00BB\u00BF";

    /// <summary>Each key, its range and the port's default (<c>ps2_config_defaults</c>).</summary>
    private static readonly (string Key, int Min, int Max, int Default)[] Keys =
    [
        ("video_mode", 0, 5, 0),
        ("filter", 0, 1, 0),
        ("frameskip", -1, 4, -1),
        ("sound", 0, 2, 2),
        ("renderer", 0, 1, 1),
    ];

    private readonly List<string> _lines;
    private readonly Dictionary<string, int> _values = new(StringComparer.Ordinal);

    private Snes9xConfig(List<string> lines)
    {
        _lines = lines;
        foreach (var (key, _, _, def) in Keys) _values[key] = def;
        foreach (var line in lines)
        {
            if (Split(line) is not { } kv) continue;
            var (key, value) = kv;
            var spec = Keys.FirstOrDefault(k => k.Key == key);
            if (spec.Key is null) continue;
            if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= spec.Min && n <= spec.Max)
                _values[key] = n;
        }
    }

    /// <summary>0 automatic, 1 NTSC 480i, 2 PAL 576i, 3 NTSC 240p, 4 PAL 288p, 5 480p (component cable only).</summary>
    public int VideoMode { get => _values["video_mode"]; set => Set("video_mode", value); }

    /// <summary>0 smooth, 1 sharp.</summary>
    public int Filter { get => _values["filter"]; set => Set("filter", value); }

    /// <summary>-1 automatic, 0 to 4 frames skipped.</summary>
    public int Frameskip { get => _values["frameskip"]; set => Set("frameskip", value); }

    /// <summary>0 off, 1 accurate, 2 fast.</summary>
    public int Sound { get => _values["sound"]; set => Set("sound", value); }

    /// <summary>0 software, 1 GS (the port's 2, "GS with checking", is for diagnosis and never offered).</summary>
    public int Renderer { get => _values["renderer"]; set => Set("renderer", value); }

    private void Set(string key, int value)
    {
        var spec = Keys.First(k => k.Key == key);
        if (value < spec.Min || value > spec.Max) throw new ArgumentOutOfRangeException(key, value, TextFormat.With(Texts.Snes9xConfig_OutOfRange, key));
        _values[key] = value;
    }

    /// <summary>The settings of the stick; the port's defaults when the file is missing, too big or unreadable.</summary>
    public static Snes9xConfig Read(string root)
    {
        var file = Path.Combine(root, RelativePath);
        try
        {
            return File.Exists(file) ? Parse(ReadAll(file)) : new Snes9xConfig([]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new Snes9xConfig([]); }
    }

    private static Snes9xConfig Parse(string text) => new(text.Replace("\r\n", "\n").Split('\n').ToList());

    private static string ReadAll(string file)
    {
        if (new FileInfo(file).Length > MaxBytes) throw new IOException(Texts.Snes9xConfig_Unreadable);
        var text = Bytes.GetString(File.ReadAllBytes(file));
        return text.StartsWith(Bom, StringComparison.Ordinal) ? text[Bom.Length..] : text;
    }

    /// <summary>The text of the file: the known keys changed in place (or added at the end), every other line kept. LF, no BOM.</summary>
    public string ToText()
    {
        var lines = new List<string>(_lines);
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var written = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Count; i++)
        {
            if (Split(lines[i]) is not { } kv || !_values.ContainsKey(kv.Key)) continue;
            var key = kv.Key;
            written.Add(key);   // a repeated key: every one is changed, so whichever the emulator takes says the same
            var hash = lines[i].IndexOf('#');
            lines[i] = key + "=" + _values[key].ToString(CultureInfo.InvariantCulture) + (hash < 0 ? "" : " " + lines[i][hash..]);
        }
        foreach (var (key, _, _, _) in Keys)
            if (!written.Contains(key)) lines.Add(key + "=" + _values[key].ToString(CultureInfo.InvariantCulture));
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>
    /// Writes <c>snes9x\ps2.cfg</c> beside as <c>.part</c> and renames it over the old one. The file is read again first, so the lines
    /// of the person and of the emulator stay; one that is there and cannot be read is not replaced.
    /// </summary>
    public void Write(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new DirectoryNotFoundException(Texts.SnesInstaller_NoStick);
        var file = Path.Combine(root, RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string text;
        try { text = File.Exists(file) ? ReadAll(file) : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new IOException(Texts.Snes9xConfig_Unreadable, e); }
        var now = Parse(text);
        foreach (var (key, value) in _values) now._values[key] = value;

        var part = file + ".part";
        var sent = Bytes.GetBytes(now.ToText());
        try
        {
            using (var s = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                s.Write(sent);
                s.Flush(true);
            }
            Copy.WrittenCheck.VerifyBytes(part, sent);
            File.Move(part, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(part)) File.Delete(part);
        }
    }

    private static (string Key, string Value)? Split(string line)
    {
        var text = line.TrimStart();
        if (text.StartsWith('#')) return null;
        var eq = text.IndexOf('=');
        if (eq <= 0) return null;
        var value = text[(eq + 1)..];
        var hash = value.IndexOf('#');
        if (hash >= 0) value = value[..hash];
        return (text[..eq].Trim(), value.Trim());
    }
}
