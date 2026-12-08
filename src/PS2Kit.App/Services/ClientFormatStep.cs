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
    public async Task<FormatStepOutcome> RunAsync(IProgress<FormatProgress> progress, CancellationToken ct)
    {
        var outcome = await client.RunAsync(disk, profile, progress, ct);
        return outcome switch
        {
            FormatOutcome.Ready ready => new FormatStepOutcome.Formatted(ready.Layout.Root),
            FormatOutcome.Declined => new FormatStepOutcome.Declined(),
            FormatOutcome.Failed failed => new FormatStepOutcome.Failed(failed.Failure),
            // FormatOutcome has a private constructor: these three are all there is.
            _ => throw new System.Diagnostics.UnreachableException(),
        };
    }
}
