using System.Diagnostics;

namespace PS2Kit.App.Services;

/// <summary>What the program asks of Windows outside its own windows; kept apart so it can be faked.</summary>
public interface IShellService
{
    /// <summary>Shows the folder in the Windows Explorer (created first when missing, so the button always works).</summary>
    void OpenFolder(string path);

    /// <summary>Opens one of the program's own pages in the browser. Only <c>https</c> addresses are opened.</summary>
    void OpenPage(string url);
}

public sealed class ShellService : IShellService
{
    public void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            // The path is one argument of its own: never parsed as options of the Explorer.
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false })?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }

    public void OpenPage(string url)
    {
        if (!IsWebPage(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Only an absolute <c>https</c> address goes to Windows: never a file, a program or another scheme.</summary>
    internal static bool IsWebPage(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0;
}
