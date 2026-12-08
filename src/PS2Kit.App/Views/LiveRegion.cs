using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PS2Kit.App.Views;

/// <summary>
/// Makes screen readers speak a text that changed by itself: <c>LiveSetting</c> alone does nothing in WPF, the event has
/// to be raised.
/// </summary>
internal static class LiveRegion
{
    /// <summary>Replaced only by tests, which have no screen reader to listen.</summary>
    internal static Action<AutomationPeer> Raise { get; set; } = peer => peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    /// <summary>
    /// After the layout, because the text usually appears together with the box around it, and what is still hidden is not
    /// in the tree that screen readers see.
    /// </summary>
    public static void Announce(TextBlock text) => text.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (text.Text.Length > 0 && text.IsVisible && UIElementAutomationPeer.CreatePeerForElement(text) is { } peer) Raise(peer);
    });
}
