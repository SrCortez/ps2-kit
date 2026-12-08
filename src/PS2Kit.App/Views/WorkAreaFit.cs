using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace PS2Kit.App.Views;

/// <summary>How a window sits in the screen's work area (the screen minus the Windows taskbar).</summary>
public enum WorkAreaMode
{
    /// <summary>Nothing is done.</summary>
    None,

    /// <summary>Never bigger than the work area, and moved inside it if it sticks out (dialogs: they open over their owner).</summary>
    Contain,

    /// <summary>
    /// Opens no bigger than the work area, and centred in it (the main window). No maximum size is set: the window is resizable,
    /// and may be dragged to a bigger monitor or maximised later.
    /// </summary>
    Center,
}

/// <summary>
/// Keeps windows inside the work area of the monitor they are on, so a 1366 x 768 notebook never gets a window taller than the
/// screen. Use <c>views:WorkAreaFit.Mode="Contain"</c> on a dialog and <c>Center</c> on the main window.
/// </summary>
public static class WorkAreaFit
{
    public static readonly DependencyProperty ModeProperty =
        DependencyProperty.RegisterAttached("Mode", typeof(WorkAreaMode), typeof(WorkAreaFit), new PropertyMetadata(WorkAreaMode.None, OnModeChanged));

    public static WorkAreaMode GetMode(DependencyObject d) => (WorkAreaMode)d.GetValue(ModeProperty);

    public static void SetMode(DependencyObject d, WorkAreaMode value) => d.SetValue(ModeProperty, value);

    /// <summary>The limits a window of the given size gets in an area.</summary>
    public readonly record struct Limits(double MaxWidth, double MaxHeight, double MinWidth, double MinHeight);

    /// <summary>The largest size allowed, and the minimum size lowered so that it never exceeds the largest.</summary>
    public static Limits LimitsFor(Rect area, double minWidth, double minHeight) =>
        new(area.Width, area.Height, Math.Min(minWidth, area.Width), Math.Min(minHeight, area.Height));

    /// <summary>The top-left corner of a window of <paramref name="size"/> centred in <paramref name="area"/>.</summary>
    public static Point CenterIn(Rect area, Size size) =>
        new(area.Left + Math.Max(0, area.Width - size.Width) / 2, area.Top + Math.Max(0, area.Height - size.Height) / 2);

    /// <summary>The top-left corner of a window moved the least needed to lie inside <paramref name="area"/>.</summary>
    public static Point MoveInside(Rect area, Point topLeft, Size size) =>
        new(Math.Max(area.Left, Math.Min(topLeft.X, area.Right - size.Width)),
            Math.Max(area.Top, Math.Min(topLeft.Y, area.Bottom - size.Height)));

    /// <summary>A work area in device pixels (what Windows reports) turned into device-independent units for a window at <paramref name="dpiScale"/>.</summary>
    public static Rect ToDips(int left, int top, int right, int bottom, double dpiScale)
    {
        var s = dpiScale <= 0 ? 1 : dpiScale;
        return new Rect(left / s, top / s, (right - left) / s, (bottom - top) / s);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>
    /// The work area of the monitor the window (or its owner, for a dialog) is on, in device-independent units; the primary
    /// screen's when the window has no handle yet or Windows does not answer.
    /// </summary>
    public static Rect WorkAreaOf(Window window)
    {
        try
        {
            var anchor = window.Owner ?? window;
            var hwnd = new WindowInteropHelper(anchor).Handle;
            if (hwnd == IntPtr.Zero) hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return SystemParameters.WorkArea;
            var monitor = MonitorFromWindow(hwnd, 2 /* nearest */);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return SystemParameters.WorkArea;
            var scale = VisualTreeHelper.GetDpi(anchor).DpiScaleX;
            return ToDips(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom, scale);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            return SystemParameters.WorkArea;
        }
    }

    // What the window had in XAML (minimum, maximum, size), so that the limits are worked out from it for the monitor it opens on.
    private static readonly DependencyProperty OriginalProperty =
        DependencyProperty.RegisterAttached("Original", typeof(Size[]), typeof(WorkAreaFit));

    private static void OnModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Window window || (WorkAreaMode)e.NewValue == WorkAreaMode.None) return;
        if (window.GetValue(OriginalProperty) is null)
            window.SetValue(OriginalProperty, new[]
            {
                new Size(window.MinWidth, window.MinHeight), new Size(window.MaxWidth, window.MaxHeight),
                // NaN (size by content) has no Size: 0 stands for "not set".
                new Size(double.IsNaN(window.Width) ? 0 : window.Width, double.IsNaN(window.Height) ? 0 : window.Height),
            });
        Limit(window, SystemParameters.WorkArea);   // the primary screen until the window has a handle
        window.SourceInitialized -= OnSourceInitialized;
        window.SourceInitialized += OnSourceInitialized;
        window.Loaded -= OnLoaded;
        window.Loaded += OnLoaded;
    }

    private static void Limit(Window window, Rect area)
    {
        var original = (Size[])window.GetValue(OriginalProperty);
        var limits = LimitsFor(area, original[0].Width, original[0].Height);
        if (GetMode(window) == WorkAreaMode.Center)
        {
            // The minimum first: a width below the old minimum would be pushed back up.
            window.MinWidth = limits.MinWidth;
            window.MinHeight = limits.MinHeight;
            if (original[2].Width > 0) window.Width = Math.Min(original[2].Width, limits.MaxWidth);
            if (original[2].Height > 0) window.Height = Math.Min(original[2].Height, limits.MaxHeight);
            return;
        }
        window.MaxWidth = Math.Min(original[1].Width, limits.MaxWidth);
        window.MaxHeight = Math.Min(original[1].Height, limits.MaxHeight);
        window.MinWidth = limits.MinWidth;
        window.MinHeight = limits.MinHeight;
    }

    private static void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (sender is Window window) Limit(window, WorkAreaOf(window));
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window) return;
        var area = WorkAreaOf(window);
        var size = new Size(window.ActualWidth, window.ActualHeight);
        var spot = GetMode(window) == WorkAreaMode.Center
            ? CenterIn(area, size)
            : MoveInside(area, new Point(window.Left, window.Top), size);
        if (!double.IsNaN(spot.X)) window.Left = spot.X;
        if (!double.IsNaN(spot.Y)) window.Top = spot.Y;
    }
}
