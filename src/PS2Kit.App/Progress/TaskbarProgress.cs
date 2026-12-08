using System.Windows;
using System.Windows.Shell;
using System.Windows.Threading;

namespace PS2Kit.App.Progress;

/// <summary>Real taskbar: drives the <see cref="TaskbarItemInfo"/> of the main window. Safe to call from any thread.</summary>
public sealed class TaskbarProgress(Func<TaskbarItemInfo?> item) : ITaskbarProgress
{
    // Created on the UI thread (App.OnStartup). The window is looked up there too: Application.MainWindow refuses any other thread.
    private readonly Dispatcher _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

    public void Set(TaskbarState state, double value01) => OnUiThread(info =>
    {
        info.ProgressState = state switch
        {
            TaskbarState.Normal => TaskbarItemProgressState.Normal,
            TaskbarState.Paused => TaskbarItemProgressState.Paused,
            TaskbarState.Error => TaskbarItemProgressState.Error,
            TaskbarState.Indeterminate => TaskbarItemProgressState.Indeterminate,
            _ => TaskbarItemProgressState.None,
        };
        info.ProgressValue = Math.Clamp(value01, 0, 1);
    });

    public void Clear() => OnUiThread(info =>
    {
        info.ProgressState = TaskbarItemProgressState.None;
        info.ProgressValue = 0;
    });

    private void OnUiThread(Action<TaskbarItemInfo> act)
    {
        if (_dispatcher.CheckAccess()) Apply();
        else _dispatcher.BeginInvoke(Apply);

        void Apply()
        {
            if (item() is { } info) act(info);
        }
    }
}
