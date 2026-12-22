using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Elevation;

/// <summary>
/// What the elevated process is asked to do. It travels as one Base64Url argument, never in a temporary file that
/// another program could change after the user said yes.
/// </summary>
/// <param name="ProtectedRoots">
/// What the normal process protects. The elevated one may run under another account, so it adds these to its own.
/// </param>
/// <param name="Language">
/// "pt" or "en": the texts this process sends back are in the language of the window, whatever the language of the account
/// it runs under. Anything else refuses the request.
/// </param>
/// <param name="EraseApaMark">
/// Erase a disk in the classic PS2 format too, only if its block 0 has this mark (<see cref="ApaHeader.Mark"/>; see
/// <see cref="DiskFormatter.Run"/>). Any goal. Null: such a disk stops the formatting.
/// </param>
internal sealed record FormatRequest(
    int Version, DiskIdentity Disk, ProfileId Profile, string Pipe, string Token, IReadOnlyList<string> ProtectedRoots, string Language, string? EraseApaMark)
{
    /// <summary>2 since stage 11 (<see cref="EraseApaMark"/>), 3 since stage 13 (<see cref="Language"/>): older requests are refused.</summary>
    public const int CurrentVersion = 3;
    public const int MaxArgumentLength = 16_384;
    private const int MaxText = 1024;
    private const int MaxRoots = 64;

    /// <param name="language">Null: the language of the window (<see cref="PS2Kit.App.Language.Current"/>).</param>
    public static FormatRequest Create(DiskIdentity disk, ProfileId profile, IReadOnlyList<string> protectedRoots, string? eraseApaMark = null,
        string? language = null) => new(
        CurrentVersion, disk, profile,
        "PS2Kit.Formatar." + RandomNumberGenerator.GetHexString(32, lowercase: true),
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)),
        protectedRoots, language ?? global::PS2Kit.App.Language.Current, eraseApaMark);

    public string ToArgument() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(this, JsonSerializerOptions.Strict));

    /// <summary>Null for anything that is not exactly a request of this version.</summary>
    public static FormatRequest? TryParse(string? argument)
    {
        // The decoder forgives blanks and padding; this does not.
        if (argument is null || argument.Length is 0 or > MaxArgumentLength
            || argument.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            return null;
        try
        {
            var request = JsonSerializer.Deserialize<FormatRequest>(Base64Url.DecodeFromChars(argument), JsonSerializerOptions.Strict);
            return request is not null && request.IsValid() ? request : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private bool IsValid() =>
        Version == CurrentVersion
        && Disk is { Number: >= 0, SizeBytes: > 0 }
        && new[] { Disk.Serial, Disk.UniqueId, Disk.LayoutId }.All(t => t is null || t.Length <= MaxText)
        && Enum.IsDefined(Profile)
        && Language is global::PS2Kit.App.Language.Portuguese or global::PS2Kit.App.Language.English
        && (EraseApaMark is null || ApaHeader.IsMark(EraseApaMark))
        && Regex.IsMatch(Pipe, @"^PS2Kit\.Formatar\.[0-9a-f]{32}\z")
        && Regex.IsMatch(Token, @"^[A-Za-z0-9_-]{43}\z")
        && ProtectedRoots.Count is > 0 and <= MaxRoots
        && ProtectedRoots.All(r => !string.IsNullOrWhiteSpace(r) && r.Length <= MaxText);
}

/// <summary>One message of the pipe. Everything but <see cref="Cancel"/> goes from the elevated process to the window.</summary>
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(Progress), "progress")]
[JsonDerivedType(typeof(Ready), "ready")]
[JsonDerivedType(typeof(Failed), "failed")]
[JsonDerivedType(typeof(Cancelled), "cancelled")]
[JsonDerivedType(typeof(Cancel), "cancel")]
internal abstract record PipeMessage
{
    /// <summary>Always the first message: proves who is talking.</summary>
    public sealed record Hello(string Token) : PipeMessage;
    public sealed record Progress(FormatProgress Value) : PipeMessage;
    /// <param name="Layout">What was read back from the disk and matched the plan.</param>
    /// <param name="LayoutId">See <see cref="DiskReadBack"/>.</param>
    public sealed record Ready(ActualLayout Layout, string? LayoutId) : PipeMessage;
    public sealed record Failed(DiskFailure Failure) : PipeMessage;
    /// <summary>Stopped in time: nothing was erased.</summary>
    public sealed record Cancelled : PipeMessage;
    /// <summary>The only thing the window may say.</summary>
    public sealed record Cancel : PipeMessage;
}

/// <summary>Versioned JSON with a 4-byte length in front (little-endian).</summary>
internal static class PipeMessages
{
    /// <summary>2 since stage 11: <see cref="ActualLayout.PartitionType"/> and <see cref="DiskFailure.Kind"/>.</summary>
    public const int Version = 2;
    public const int MaxBytes = 128 * 1024;
    private const int MaxText = 4000;

    private sealed record Envelope(int Version, PipeMessage Message);

    public static byte[] Encode(PipeMessage message)
    {
        // The result must never be lost for being long. Only a Windows text can be, and its beginning is what matters.
        if (message is PipeMessage.Failed { Failure: var f })
            message = new PipeMessage.Failed(f with { What = Cut(f.What), Safe = Cut(f.Safe), Do = Cut(f.Do), Details = Cut(f.Details) });

        var json = JsonSerializer.SerializeToUtf8Bytes(new Envelope(Version, message), JsonSerializerOptions.Strict);
        if (json.Length > MaxBytes) throw new InvalidDataException(string.Format(Format.Culture, Strings.Pipe_Size, json.Length));
        var framed = new byte[4 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(framed, json.Length);
        json.CopyTo(framed, 4);
        return framed;

        static string Cut(string text) => text.Length <= MaxText ? text : text[..MaxText];
    }

    public static async Task WriteAsync(Stream stream, PipeMessage message) =>
        await stream.WriteAsync(Encode(message)).ConfigureAwait(false);

    /// <param name="testRoot">Only for tests whose "drive" is a folder: the one root accepted besides a drive letter.</param>
    /// <exception cref="InvalidDataException">Not a message of this version.</exception>
    /// <exception cref="IOException">The other side is gone.</exception>
    public static async Task<PipeMessage> ReadAsync(Stream stream, CancellationToken ct, string? testRoot = null)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxBytes) throw new InvalidDataException(string.Format(Format.Culture, Strings.Pipe_BadLength, length));
        var json = new byte[length];
        await stream.ReadExactlyAsync(json, ct).ConfigureAwait(false);
        try
        {
            if (JsonSerializer.Deserialize<Envelope>(json, JsonSerializerOptions.Strict) is { Version: Version } envelope
                && IsValid(envelope.Message, testRoot))
                return envelope.Message;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            throw new InvalidDataException(Strings.Pipe_Unreadable, e);
        }
        throw new InvalidDataException(Strings.Pipe_OtherVersion);
    }

    private static bool IsValid(PipeMessage message, string? testRoot) => message switch
    {
        PipeMessage.Progress { Value: var p } => Enum.IsDefined(p.Stage) && p.Percent is >= 0 and <= 100,
        // A mark only with the classic format, and always with it: the window sends it back as the yes of the person.
        PipeMessage.Failed { Failure: var f } => f.Kind switch
        {
            FailureKind.Other => f.ApaMark is null,
            FailureKind.ApaFound => f.Untouched && ApaHeader.IsMark(f.ApaMark),
            _ => false,
        },
        PipeMessage.Ready { Layout: var l, LayoutId: var id } =>
            (Regex.IsMatch(l.Root, @"^[A-Z]:\\\z") || (testRoot is not null && l.Root == testRoot))
            && l.ClusterBytes > 0
            // The only tables we write, as DiskNative writes their ids, each with the layout of its own kind.
            && (id is null || Regex.IsMatch(id, @"^MBR:[0-9A-F]{8}\z")
                ? l.IsMbr && l.PartitionType is null
                : Regex.IsMatch(id, @"^GPT:\{[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}\}\z") && !l.IsMbr && l.PartitionType == GptBasicData),
        _ => true,
    };

    /// <summary>The GPT type "basic data", the only one the goal "HD interno do PS2" writes (DiskNative.BasicData).</summary>
    private static readonly Guid GptBasicData = new("EBD0A0A2-B9E5-4433-87C0-68B6B72699C7");
}
