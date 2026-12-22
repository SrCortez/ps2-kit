using PS2Kit.App.Elevation;
using PS2Kit.Core.Client;
using PS2Kit.Core.Disks;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Services;

/// <summary>
/// The stick-update job's formatting, done only through the path of the Formatar screen: the same <see cref="IFormatClient"/> the
/// Formatar screen uses, with the identity the user saw and the chosen profile. Nothing of that path changes. Cancellation
/// in time comes out as <see cref="OperationCanceledException"/>, as from the client itself.
/// </summary>
public sealed class ClientFormatStep(IFormatClient client, DiskIdentity disk, ProfileId profile) : IFormatStep
{
    /// <summary>The goals of the update screen (<c>ClientViewModel.Profiles</c>). A saved job is a file: it may say anything.</summary>
    private static readonly ProfileId[] Allowed = [ProfileId.Ps2ExFat, ProfileId.Ps2Fat32];

    public async Task<FormatStepOutcome> RunAsync(IProgress<FormatProgress> progress, CancellationToken ct)
    {
        // Never the internal PS2 hard disk, nor any other goal, whatever the job says: refused before Windows asks anything.
        if (!Allowed.Contains(profile))
            return new FormatStepOutcome.Failed(new DiskFailure(Strings.Elevation_RequestWhat, Strings.Elevation_NotTouched,
                Strings.Elevation_RequestDo, string.Format(Format.Culture, Strings.Elevation_NotOnUpdate, (int)profile)) { Untouched = true });
        var outcome = await client.RunAsync(disk, profile, progress, ct);
        return outcome switch
        {
            FormatOutcome.Ready ready => new FormatStepOutcome.Formatted(ready.Layout.Root),
            FormatOutcome.Declined => new FormatStepOutcome.Declined(),
            // The classic PS2 format: this screen has no box to erase it, so the person is sent to the Formatar screen. The
            // job stays as before the formatting (backup kept), to take up again or discard.
            FormatOutcome.Failed { Failure: { Kind: FailureKind.ApaFound, Untouched: true } apa } =>
                new FormatStepOutcome.Failed(apa with { Do = Strings.Client_ApaUseFormatar }),
            FormatOutcome.Failed failed => new FormatStepOutcome.Failed(failed.Failure),
            // FormatOutcome has a private constructor: these three are all there is.
            _ => throw new System.Diagnostics.UnreachableException(),
        };
    }
}
