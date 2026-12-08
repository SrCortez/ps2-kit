using System.Windows;
using System.Windows.Input;

namespace PS2Kit.App.Views;

/// <summary>
/// WPF presses a button with an access key (<c>_P</c>) also when the bare letter is typed while a control that takes no
/// text has the focus. Here an access key only works with Alt held, so a stray letter never starts a copy or a job.
/// </summary>
public static class AccessKeyGuard
{
    /// <summary>Whether an access key typed with these modifiers must be ignored (no Alt).</summary>
    public static bool ShouldIgnore(ModifierKeys modifiers) => !modifiers.HasFlag(ModifierKeys.Alt);

    /// <summary>
    /// Whether this is the access key WPF uses for the default button (Enter) or the cancel button (Esc): both always work,
    /// every dialog needs them.
    /// </summary>
    public static bool IsDialogKey(string key) => key is "\r" or "\x001B";

    private static bool _registered;

    /// <summary>Installs the rule for every element of the program; call once at startup.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(UIElement), AccessKeyManager.AccessKeyPressedEvent,
            new AccessKeyPressedEventHandler(OnAccessKeyPressed));
    }

    private static void OnAccessKeyPressed(object sender, AccessKeyPressedEventArgs e)
    {
        // Enter (IsDefault) and Esc (IsCancel) are routed by WPF as access keys too; they must always work.
        if (AccessKeyGuard.IsDialogKey(e.Key) || !ShouldIgnore(Keyboard.Modifiers)) return;
        e.Target = null;
        e.Handled = true;
    }
}
