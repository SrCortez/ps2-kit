using PS2Kit.App.Services;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Sharing;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// "Jogos" with the network library chosen in the drive box (stage 12): a fixed banner, and the functions that stay closed
/// there say why. The backend refuses the same things again (see <see cref="WriteRules"/>).
/// </summary>
public sealed partial class GamesViewModel
{
    // The yes to copy, for the queue that is running now (asked once, before the first game).
    private bool _copyAllowed;

    /// <summary>Tells whether a root is the network library; null (always false) while the function is hidden.</summary>
    public Func<string, bool>? IsNetworkLibraryRoot { get; init; }

    /// <summary>True while the chosen target is the network library.</summary>
    public bool IsNetworkLibrary => Target is { } t && IsNetworkLibraryRoot?.Invoke(t.Root) == true;

    /// <summary>The fixed line over the screen in the network library; empty elsewhere.</summary>
    public string NetworkBanner => IsNetworkLibrary ? Strings.Net_Banner : "";

    partial void OnTargetChanged(DriveTarget? value)
    {
        OnPropertyChanged(nameof(IsNetworkLibrary));
        OnPropertyChanged(nameof(NetworkBanner));
    }

    /// <summary>Why <paramref name="action"/> is closed here; empty when it is open.</summary>
    private string NetReason(TargetAction action) => IsNetworkLibrary ? WriteRules.ClosedText(action) : "";

    /// <summary>Why this game cannot be renamed or removed here (a game in parts, a PS1 game); empty when it can.</summary>
    private string NetGameReason(InstalledGameViewModel? game) =>
        !IsNetworkLibrary || game is null ? ""
        : game.Model.Storage == GameStorage.Ul ? Strings.Net_UlOnlyListed
        : game.IsPs1 ? Strings.Net_NoPs1
        : "";

    /// <summary>A second name takes no space: in the network library the list to add does not judge the free space.</summary>
    private DriveTarget ForChecks(DriveTarget target) => IsNetworkLibrary ? target with { FreeBytes = long.MaxValue } : target;

    /// <summary>"OPL antigo" and "Gravar como ZSO" stay off in the network library, with the reason.</summary>
    private bool RefuseOptionHere(bool value, TargetAction action)
    {
        if (!value || !IsNetworkLibrary) return false;
        SetStatus(WriteRules.ClosedText(action), isError: true);
        return true;
    }

    /// <summary>
    /// Before adding to the network library: when a game cannot get a second name (other disk, not NTFS), asks once whether
    /// to copy. False when the person said no: then nothing is added.
    /// </summary>
    private bool AgreesToCopy(IReadOnlyList<PendingGameViewModel> queue, DriveTarget target, out bool copyAllowed)
    {
        copyAllowed = false;
        if (!IsNetworkLibrary || !queue.Any(p => _backend.MustCopyToLibrary(p.Model, target))) return true;
        if (!_dialogs.Confirm(Strings.Net_CopyQuestion))
        {
            SetStatus(Strings.Net_CopyDeclined);
            return false;
        }
        copyAllowed = true;
        return true;
    }

    /// <summary>Where the original of a game of the network library is; <see cref="LinkState.Unknown"/> when it cannot be read.</summary>
    private LinkState OriginalOf(string root, InstalledGameViewModel row)
    {
        try { return _backend.LinkStateOf(root, row.Model) ?? LinkState.Unknown; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return LinkState.Unknown; }
    }

    /// <summary>The line of the delete question that says why the game file goes to the Recycle Bin; null when it does not.</summary>
    internal static string? RecycleReason(LinkState state) => state switch
    {
        LinkState.OriginalInGamesFolder => null,
        LinkState.OriginalElsewhere => Strings.Net_OriginalMoved,
        LinkState.OnlyCopy => Strings.Net_OriginalGone,
        _ => Strings.Net_OriginalUnknown,
    };
}
