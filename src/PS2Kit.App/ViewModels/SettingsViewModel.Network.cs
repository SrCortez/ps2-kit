using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.Core;
using PS2Kit.Core.Sharing;

namespace PS2Kit.App.ViewModels;

/// <summary>What the card "Biblioteca de rede" needs: the rule of the folder and the limits of this PC, read at each use.</summary>
public sealed record NetworkChoice(NetworkLibrary Rule, Func<NetworkLibraryLimits> Limits);

/// <summary>
/// The card "Biblioteca de rede (opcional)" (stage 12). Without a <see cref="NetworkChoice"/> (the switch is off) the card is
/// not shown, a saved library is not read nor written, and the games folders are chosen as before.
/// </summary>
public sealed partial class SettingsViewModel
{
    private NetworkChoice? _network;

    /// <summary>True when the network library is shown (the switch is on).</summary>
    /// <summary>True while a network library is shown and kept: the reports about the games folder speak of it.</summary>
    private bool HasNetworkFolder => ShowsNetwork && NetworkFolder is not null;

    public bool ShowsNetwork => _network is not null;

    /// <summary>The library folder, or null when there is none (or the function is hidden).</summary>
    [ObservableProperty] public partial string? NetworkFolder { get; private set; }

    /// <summary>The last refusal or notice of the card; null when there is nothing to say.</summary>
    [ObservableProperty] public partial string? NetworkMessage { get; private set; }

    /// <summary>The last refusal of the PS1 folder; null when there is nothing to say.</summary>
    [ObservableProperty] public partial string? Ps1Message { get; private set; }

    /// <summary>Raised after the library was chosen or left.</summary>
    public event Action? NetworkFolderChanged;

    /// <summary>The help page "Jogar pela rede" of the program's repository.</summary>
    public static string NetworkHelpUrl => ProductInfo.SourceUrl + "/blob/main/docs/ajuda/jogar-pela-rede.md";

    // Compares two folders by text and by real place; text only when none is given (tests).
    private Func<string, string, bool> _nests = NestsByText;

    private void LoadNetwork(NetworkChoice? network, Func<string, string, bool>? nests)
    {
        _network = network;
        _nests = nests ?? NestsByText;
        NetworkFolder = network is null ? null : _backend.LoadSettings().NetworkFolder?.Path;
    }

    [RelayCommand]
    private async Task ChooseNetworkFolderAsync()
    {
        if (_network is not { } network) return;
        var folder = _dialogs.PickFolder(Strings.Net_PickerTitle);
        if (string.IsNullOrWhiteSpace(folder)) return;
        NetworkMessage = null;
        string? why = null;
        // The rule asks Windows about the disk (it may take a moment): off the screen thread.
        await _offScreen(() => why = network.Rule.WhyNot(folder, network.Limits()));
        if (why is not null)
        {
            NetworkMessage = why;
            return;
        }
        if (!_dialogs.ConfirmDanger(string.Format(Format.Culture, Strings.Net_Confirm, folder), Strings.Net_ConfirmYes)) return;
        NetworkFolder? accepted = null;
        Exception? refused = null;
        await _offScreen(() =>
        {
            // Judged again after the yes: the folder may have changed while the question was open.
            try { accepted = network.Rule.Accept(folder, network.Limits()); }
            catch (NetworkLibraryException e) { refused = e; }
        });
        if (accepted is null)
        {
            NetworkMessage = refused is null ? null : ErrorReporter.DoText(refused);
            return;
        }
        _backend.SaveSettings(_backend.LoadSettings() with { NetworkFolder = accepted });
        NetworkFolder = accepted.Path;
        NetworkMessage = string.Format(Format.Culture, Strings.Net_Chosen, accepted.Path);
        NetworkFolderChanged?.Invoke();
    }

    [RelayCommand]
    private void ClearNetworkFolder()
    {
        if (_network is null || NetworkFolder is null) return;
        _backend.SaveSettings(_backend.LoadSettings() with { NetworkFolder = null });
        NetworkFolder = null;
        NetworkMessage = Strings.Net_Stopped;
        NetworkFolderChanged?.Invoke();
    }

    [RelayCommand]
    private void OpenNetworkHelp() => _shell.OpenPage(NetworkHelpUrl);

    /// <summary>
    /// A games folder (PS2 or PS1) may not be, contain or sit inside the network library: what is changed in the library
    /// must never reach the originals. Checked always, by real place, against the library kept in the settings, even with
    /// the function hidden (an old settings file may keep one); the refusal then does not name it.
    /// </summary>
    private bool NestsWithNetwork(string folder) =>
        _backend.LoadSettings().NetworkFolder?.Path is { Length: > 0 } library && _nests(folder, library);

    /// <summary>The refusal of a games folder that nests with the library; it names the library only while it is shown.</summary>
    private string NestedText => ShowsNetwork ? Strings.Net_GamesFolderInside : Strings.Net_FolderInUse;

    private static bool NestsByText(string a, string b)
    {
        try
        {
            var x = Path.GetFullPath(a).TrimEnd('\\');
            var y = Path.GetFullPath(b).TrimEnd('\\');
            return Inside(x, y) || Inside(y, x);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return true; }

        static bool Inside(string child, string parent) =>
            string.Equals(child, parent, StringComparison.OrdinalIgnoreCase)
            || child.StartsWith(parent + '\\', StringComparison.OrdinalIgnoreCase);
    }
}
