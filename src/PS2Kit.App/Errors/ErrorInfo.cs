using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Errors;

/// <summary>An error for the user in four parts; only <see cref="Details"/> may hold technical text.</summary>
public sealed record ErrorInfo(string What, string Safe, string Do, string Details)
{
    public static ErrorInfo From(DiskFailure f) => new(f.What, f.Safe, f.Do, f.Details);
}
