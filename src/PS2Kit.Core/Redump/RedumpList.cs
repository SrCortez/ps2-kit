using System.IO.Compression;
using System.Xml;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Redump;

/// <summary>A Redump list that cannot be used. The message, in pt-BR, says what to do.</summary>
public sealed class RedumpListException(string message, Exception? inner = null) : Exception(message, inner)
{
    public static string NotAListText => Texts.RedumpList_NotAListText;

    public static string OtherConsoleText => Texts.RedumpList_OtherConsoleText;

    public static string SavedUnreadableText => Texts.RedumpList_SavedUnreadableText;
}

/// <summary>Known: the MD5 is in the list. NotComparable: an image of CD size, which the list keeps in another layout. Different: none matches.</summary>
public enum RedumpVerdict { Known, NotComparable, Different }

public sealed record RedumpAnswer(RedumpVerdict Verdict, IReadOnlyList<string> Names);

/// <summary>
/// The consoles whose list the program reads, each with its file in the data folder and its copy in libretro-database (which
/// keeps the Redump and No-Intro lists; see the project's internal evaluation notes). Nothing of the lists is in the program.
/// </summary>
/// <param name="Source">Who keeps the originals' list: "Redump" (discs) or "No-Intro" (cartridges).</param>
/// <param name="ApproxMegabytes">About how big the download is, to tell the person before it starts.</param>
public sealed record RomListKind(string Key, string DisplayName, string FileName, string LibretroPath, string Source, int ApproxMegabytes)
{
    public static RomListKind Ps2 => new("ps2", "PlayStation 2", "ps2.dat", "metadat/redump/Sony - PlayStation 2.dat", "Redump", 4);
    public static RomListKind Ps1 => new("ps1", "PlayStation 1", "ps1.dat", "metadat/redump/Sony - PlayStation.dat", "Redump", 4);
    public static RomListKind Snes => new("snes", "Super Nintendo", "snes.dat", "metadat/no-intro/Nintendo - Super Nintendo Entertainment System.dat", "No-Intro", 1);

    /// <summary>Where the list is downloaded from (the raw file of the GitHub repository).</summary>
    public string LibretroUrl => "https://raw.githubusercontent.com/libretro/libretro-database/master/" + Uri.EscapeDataString(LibretroPath).Replace("%2F", "/");

    /// <summary>True when the name in the list's header is of this console ("Sony - PlayStation" is not "Sony - PlayStation 2").</summary>
    public bool Accepts(string system)
    {
        if (Key == "snes") return system.Contains("Super Nintendo", StringComparison.OrdinalIgnoreCase) || system.Contains("Super Famicom", StringComparison.OrdinalIgnoreCase);
        var at = system.IndexOf("PlayStation", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return false;
        var rest = system[(at + "PlayStation".Length)..].TrimStart();
        return Key == "ps2" ? rest.StartsWith('2') : rest.Length == 0 || !char.IsAsciiDigit(rest[0]) && !rest.StartsWith("Portable", StringComparison.OrdinalIgnoreCase)
            && !rest.StartsWith("Vita", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The PlayStation 2 list of Redump (an XML "datafile"), as the person downloaded it from the site. Read forward, without the DTD
/// and without fetching anything; only the MD5 of each file and the name of its game are kept. The program never downloads it.
/// </summary>
public sealed class RedumpList
{
    public const long MaxBytes = 64L * 1024 * 1024;
    public const int MaxFiles = 200_000;
    private const int MaxNamesPerMd5 = 20;

    private readonly Dictionary<string, List<string>> _byMd5;
    private readonly Dictionary<(uint Crc, long Size), List<string>> _byCrc;

    private RedumpList(string system, string version, int games, Dictionary<string, List<string>> byMd5,
        Dictionary<(uint Crc, long Size), List<string>> byCrc)
    {
        System = system;
        Version = version;
        Games = games;
        _byMd5 = byMd5;
        _byCrc = byCrc;
    }

    /// <summary>Name in the header, as the list gives it ("Sony - PlayStation 2").</summary>
    public string System { get; }

    /// <summary>Version in the header (Redump uses the date and time); empty when there is none.</summary>
    public string Version { get; }

    /// <summary>Games with at least one usable MD5.</summary>
    public int Games { get; }

    /// <summary>MD5 first; without a match, an image of CD size cannot be compared (the list keeps CDs in another layout).</summary>
    public RedumpAnswer Find(string md5, long imageBytes)
    {
        if (_byMd5.TryGetValue(md5.Trim().ToLowerInvariant(), out var names)) return new RedumpAnswer(RedumpVerdict.Known, names);
        return new RedumpAnswer(imageBytes <= DiscInspector.CdMaxBytes ? RedumpVerdict.NotComparable : RedumpVerdict.Different, []);
    }

    /// <summary>MD5 only: Known or Different (a PS1 data track, read as the list keeps it).</summary>
    public RedumpAnswer FindExact(string md5) =>
        _byMd5.TryGetValue(md5.Trim().ToLowerInvariant(), out var names) ? new RedumpAnswer(RedumpVerdict.Known, names) : new RedumpAnswer(RedumpVerdict.Different, []);

    /// <summary>CRC-32 and size (a cartridge without the copier header, as No-Intro keeps it): Known or Different.</summary>
    public RedumpAnswer FindCrc(uint crc, long size) =>
        _byCrc.TryGetValue((crc, size), out var names) ? new RedumpAnswer(RedumpVerdict.Known, names) : new RedumpAnswer(RedumpVerdict.Different, []);

    /// <summary>Reads a .dat or .xml, or a .zip holding exactly one of them.</summary>
    public static RedumpList ReadFile(string path, CancellationToken ct = default) => ReadFile(path, RomListKind.Ps2, ct);

    /// <summary>Reads a .dat or .xml (Redump's XML or libretro's text), or a .zip holding exactly one of them, of this console.</summary>
    public static RedumpList ReadFile(string path, RomListKind kind, CancellationToken ct = default)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.SequentialScan);
            return Read(file, kind, ct);
        }
        ZipArchive zip;
        try { zip = ZipFile.OpenRead(path); }
        catch (InvalidDataException e) { throw new RedumpListException(RedumpListException.NotAListText, e); }
        using (zip)
        {
            try
            {
                // The central directory is read by Entries: a broken one throws here.
                var lists = ListsIn(zip);
                if (lists.Count != 1) throw new RedumpListException(RedumpListException.NotAListText);
                using var entry = lists[0].Open();
                return Read(entry, kind, ct);
            }
            catch (InvalidDataException e) { throw new RedumpListException(RedumpListException.NotAListText, e); }
        }
    }

    /// <summary>Reads a PlayStation 2 list.</summary>
    public static RedumpList Read(Stream xml, CancellationToken ct = default) => Read(xml, RomListKind.Ps2, ct);

    /// <summary>
    /// Reads the list, in Redump's XML or in libretro's "clrmamepro" text. A list that is neither, is too big, has no usable
    /// entry or is of another console is refused.
    /// </summary>
    public static RedumpList Read(Stream input, RomListKind kind, CancellationToken ct = default)
    {
        var limited = new LimitedStream(input);
        var head = new byte[4096];
        int n = limited.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        int i = 0;
        if (n >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) i = 3;   // UTF-8 mark
        while (i < n && head[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') i++;
        var whole = new HeadThenRest(head.AsMemory(0, n), limited);
        return i < n && head[i] == '<' ? ReadXml(whole, kind, ct) : ReadText(whole, kind, ct);
    }

    private static RedumpList ReadXml(Stream xml, RomListKind kind, CancellationToken ct)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            CloseInput = false,
        };
        string? system = null, version = null, game = null;
        int files = 0;
        var acc = new Accumulator();
        try
        {
            using var reader = XmlReader.Create(xml, settings);
            bool inHeader = false;
            reader.MoveToContent();
            while (!reader.EOF)
            {
                ct.ThrowIfCancellationRequested();
                if (reader.NodeType == XmlNodeType.Element)
                {
                    switch (reader.LocalName)
                    {
                        case "header":
                            inHeader = !reader.IsEmptyElement;
                            break;
                        case "name" when inHeader:
                            system ??= reader.ReadElementContentAsString().Trim();
                            continue;   // already on the next node
                        case "version" when inHeader:
                            version ??= reader.ReadElementContentAsString().Trim();
                            continue;
                        case "game" or "machine":
                            game = reader.GetAttribute("name") ?? "";
                            break;
                        case "rom":
                            if (++files > MaxFiles) throw new RedumpListException(RedumpListException.NotAListText);
                            if (game is not null) acc.Add(game, reader.GetAttribute("md5"), reader.GetAttribute("crc"), reader.GetAttribute("size"));
                            break;
                    }
                }
                else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "header") inHeader = false;
                else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName is "game" or "machine") game = null;
                reader.Read();
            }
        }
        catch (XmlException e) { throw new RedumpListException(RedumpListException.NotAListText, e); }

        return acc.Finish(system, version, kind);
    }

    /// <summary>
    /// libretro's "clrmamepro" text: <c>clrmamepro ( name "…" version "…" )</c>, then <c>game ( name "…" rom ( name "…" size N
    /// crc HEX md5 HEX … ) )</c>. Words, quoted strings and parentheses; anything else is skipped.
    /// </summary>
    private static RedumpList ReadText(Stream input, RomListKind kind, CancellationToken ct)
    {
        string? system = null, version = null, game = null;
        int files = 0;
        var acc = new Accumulator();
        using var reader = new StreamReader(input, global::System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 64 * 1024, leaveOpen: true);
        var path = new List<string>();      // the open blocks: "clrmamepro", "game", "rom"
        string? pendingWord = null;         // a word waiting for its "(" or its value
        string? key = null;
        Dictionary<string, string>? rom = null;
        int tokens = 0;
        foreach (var token in Tokens(reader))
        {
            if ((++tokens & 0xFFF) == 0) ct.ThrowIfCancellationRequested();
            if (token == "(")
            {
                if (pendingWord is null) throw new RedumpListException(RedumpListException.NotAListText);
                path.Add(pendingWord.ToLowerInvariant());
                if (path[^1] == "rom") rom = new(StringComparer.OrdinalIgnoreCase);
                pendingWord = null;
                key = null;
                continue;
            }
            if (token == ")")
            {
                if (path.Count == 0) throw new RedumpListException(RedumpListException.NotAListText);
                var closed = path[^1];
                path.RemoveAt(path.Count - 1);
                if (closed == "rom" && rom is not null)
                {
                    if (++files > MaxFiles) throw new RedumpListException(RedumpListException.NotAListText);
                    if (game is not null) acc.Add(game, rom.GetValueOrDefault("md5"), rom.GetValueOrDefault("crc"), rom.GetValueOrDefault("size"));
                    rom = null;
                }
                else if (closed == "game") game = null;
                pendingWord = null;
                key = null;
                continue;
            }
            // A value: the word before it is its key. A word right before "(" opens a block instead.
            if (key is null)
            {
                key = token;
                pendingWord = token;
                continue;
            }
            var value = token;
            var block = path.Count > 0 ? path[^1] : "";
            switch (block)
            {
                case "clrmamepro" when key.Equals("name", StringComparison.OrdinalIgnoreCase): system ??= value.Trim(); break;
                case "clrmamepro" when key.Equals("version", StringComparison.OrdinalIgnoreCase): version ??= value.Trim(); break;
                case "game" when key.Equals("name", StringComparison.OrdinalIgnoreCase): game = value; break;
                case "rom": rom![key] = value; break;
            }
            key = null;
            pendingWord = null;
        }
        if (path.Count != 0) throw new RedumpListException(RedumpListException.NotAListText);   // cut short
        return acc.Finish(system, version, kind);
    }

    /// <summary>Words, "quoted strings" (no escapes in these lists) and the two parentheses.</summary>
    private static IEnumerable<string> Tokens(TextReader reader)
    {
        var sb = new global::System.Text.StringBuilder();
        int c;
        while ((c = reader.Read()) >= 0)
        {
            if (char.IsWhiteSpace((char)c)) continue;
            if (c is '(' or ')') { yield return ((char)c).ToString(); continue; }
            sb.Clear();
            if (c == '"')
            {
                while ((c = reader.Read()) >= 0 && c != '"')
                {
                    if (sb.Length >= 4096) throw new RedumpListException(RedumpListException.NotAListText);
                    sb.Append((char)c);
                }
                if (c < 0) throw new RedumpListException(RedumpListException.NotAListText);
                yield return sb.ToString();
                continue;
            }
            sb.Append((char)c);
            while (reader.Peek() is var p and >= 0 && !char.IsWhiteSpace((char)p) && p is not '(' and not ')' and not '"')
            {
                if (sb.Length >= 4096) throw new RedumpListException(RedumpListException.NotAListText);
                sb.Append((char)reader.Read());
            }
            yield return sb.ToString();
        }
    }

    /// <summary>Gathers the entries of either format and checks the result.</summary>
    private sealed class Accumulator
    {
        private readonly Dictionary<string, List<string>> _byMd5 = new(StringComparer.Ordinal);
        private readonly Dictionary<(uint, long), List<string>> _byCrc = new();
        private readonly HashSet<string> _games = new(StringComparer.Ordinal);

        public void Add(string game, string? md5Text, string? crcText, string? sizeText)
        {
            var used = false;
            if (GoodMd5(md5Text) is { } md5) { AddName(_byMd5, md5, game); used = true; }
            if (crcText is not null && uint.TryParse(crcText.Trim(), global::System.Globalization.NumberStyles.HexNumber, global::System.Globalization.CultureInfo.InvariantCulture, out var crc)
                && crcText.Trim().Length == 8
                && long.TryParse(sizeText, global::System.Globalization.NumberStyles.None, global::System.Globalization.CultureInfo.InvariantCulture, out var size) && size > 0)
            {
                AddName(_byCrc, (crc, size), game);
                used = true;
            }
            if (used) _games.Add(game);
        }

        private static void AddName<TKey>(Dictionary<TKey, List<string>> map, TKey key, string game) where TKey : notnull
        {
            if (!map.TryGetValue(key, out var names)) map[key] = names = [];
            // A few names are enough to show; the cap also keeps a hostile list from costing n² comparisons.
            if (names.Count < MaxNamesPerMd5 && !names.Contains(game)) names.Add(game);
        }

        public RedumpList Finish(string? system, string? version, RomListKind kind)
        {
            if (string.IsNullOrEmpty(system)) throw new RedumpListException(RedumpListException.NotAListText);
            if (!kind.Accepts(system))
                throw new RedumpListException(TextFormat.With(RedumpListException.OtherConsoleText, system, kind.DisplayName));
            if (_byMd5.Count == 0 && _byCrc.Count == 0) throw new RedumpListException(RedumpListException.NotAListText);
            return new RedumpList(system, version ?? "", _games.Count, _byMd5, _byCrc);
        }
    }

    /// <summary>The head already read, then the rest of the stream.</summary>
    private sealed class HeadThenRest(ReadOnlyMemory<byte> head, Stream rest) : Stream
    {
        private int _at;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_at < head.Length)
            {
                int n = Math.Min(count, head.Length - _at);
                head.Span.Slice(_at, n).CopyTo(buffer.AsSpan(offset, n));
                _at += n;
                return n;
            }
            return rest.Read(buffer, offset, count);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>The .dat and .xml files of a downloaded .zip (reading the list may throw <see cref="InvalidDataException"/>).</summary>
    internal static List<ZipArchiveEntry> ListsIn(ZipArchive zip) =>
        zip.Entries.Where(e => e.Length > 0 && (e.FullName.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)
                                                || e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))).ToList();

    private static string? GoodMd5(string? value)
    {
        if (value is null) return null;
        var v = value.Trim();
        return v.Length == 32 && v.All(Uri.IsHexDigit) ? v.ToLowerInvariant() : null;
    }

    /// <summary>Refuses to give more than <see cref="MaxBytes"/>: a list that big is not the PS2 list.</summary>
    private sealed class LimitedStream(Stream inner) : Stream
    {
        private long _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = inner.Read(buffer, offset, (int)Math.Min(count, MaxBytes + 1 - _read));
            _read += n;
            if (_read > MaxBytes) throw new RedumpListException(RedumpListException.NotAListText);
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
