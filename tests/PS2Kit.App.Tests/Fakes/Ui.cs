using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>
/// One STA thread with a dispatcher and the styles of the program, shared by the tests that need real controls (WPF
/// allows one Application per process). Nothing is ever shown on the desktop.
/// </summary>
internal static class Ui
{
    /// <summary>
    /// The resources of App.xaml in a plain Application. The program's own App class must never be created here: WPF calls
    /// its OnStartup as soon as the dispatcher runs, even if nobody calls Run(), and that opens the window and lists the
    /// disks of this PC.
    /// </summary>
    private static ResourceDictionary ReadStyles()
    {
        using var stream = typeof(Ui).Assembly.GetManifestResourceStream("App.xaml")!;
        var app = XDocument.Load(stream).Root!;
        var resources = app.Element(app.Name.Namespace + "Application.Resources")!;
        // App.xaml wraps its contents in an explicit ResourceDictionary (it merges the Themes files): unwrap it.
        var content = resources.Elements().SingleOrDefault(e => e.Name.LocalName == "ResourceDictionary") ?? resources;
        var dictionary = new XElement(app.Name.Namespace + "ResourceDictionary",
            app.Attributes().Where(a => a.IsNamespaceDeclaration), content.Nodes());
        return (ResourceDictionary)XamlReader.Parse(dictionary.ToString()
            .Replace("\"clr-namespace:PS2Kit.App.Converters\"", "\"clr-namespace:PS2Kit.App.Converters;assembly=PS2Kit.App\""));
    }

    private static readonly Lazy<Dispatcher> Thread = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                // Explicit shutdown: closing a window made by a test must not end it.
                _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, Resources = ReadStyles() };
            }
            catch (Exception e)
            {
                ready.SetException(e);
                return;
            }
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });

    private static readonly object OneAtATime = new();

    /// <summary>
    /// One test body at a time: they share the dispatcher and some of its static hooks (the live-region announcer), so
    /// bodies that wait on each other's turns would hear each other's screens.
    /// </summary>
    public static void Run(Func<Task> body)
    {
        lock (OneAtATime)
            Thread.Value.InvokeAsync(body).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
    }

    /// <summary>The Apps tab over a fake backend, for tests that only need the window to be built.</summary>
    public static PS2Kit.App.ViewModels.AppsViewModel Apps() => new(new FakeAppsBackend(), new FakeDialogs(), () => false);

    /// <summary>The Temas tab over a fake backend: no internet.</summary>
    public static PS2Kit.App.ViewModels.ThemesViewModel Themes() => new(new FakeThemesBackend(), new FakeDialogs());

    /// <summary>Lets bindings, layout and everything already queued happen.</summary>
    public static Task Settle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    /// <summary>Gives the element a real input source: a message-only window, which can never be seen or focused.</summary>
    public static HwndSource Host(FrameworkElement element) => Host(element, 1084, 900);

    /// <summary>The same, with the size of the window's content area (the program's minimum window is 1000 x 560 with its frame; the sizes of the Jogos tab are in GamesLayoutTests).</summary>
    public static HwndSource Host(FrameworkElement element, int width, int height) =>
        new(new HwndSourceParameters("PS2Kit.Teste", width, height) { ParentWindow = new IntPtr(-3), WindowStyle = 0 })
        {
            SizeToContent = SizeToContent.Manual,
            RootVisual = element,
        };

    /// <summary>The key as WPF delivers it to the focused element: the preview first, then the key itself.</summary>
    public static void PressKey(UIElement target, Key key, bool repeat = false)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("O elemento não está numa janela.");
        KeyEventArgs Args(RoutedEvent routed)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = routed };
            if (repeat) typeof(KeyEventArgs).GetMethod("SetRepeat", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(args, [true]);
            return args;
        }
        var preview = Args(Keyboard.PreviewKeyDownEvent);
        target.RaiseEvent(preview);
        if (!preview.Handled) target.RaiseEvent(Args(Keyboard.KeyDownEvent));
    }

    /// <summary>Turns on what the style shows for keyboard focus without taking the focus of anything on this PC.</summary>
    public static void ShowFocusCue(UIElement element, bool on = true)
    {
        var key = (DependencyPropertyKey)typeof(UIElement)
            .GetField("IsKeyboardFocusedPropertyKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        element.SetValue(key, on);
    }

    public static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit) yield return hit;
            foreach (var deep in All<T>(child)) yield return deep;
        }
    }
}
