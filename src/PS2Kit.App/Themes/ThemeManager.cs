using System.Windows;

namespace PS2Kit.App.Themes;

/// <summary>
/// Swaps the colour dictionary of the program between the light colours and the Windows High Contrast ones. Styles and
/// views read colours with DynamicResource, so the swap shows at once, with no restart.
/// </summary>
public static class ThemeManager
{
    private const string LightColors = "pack://application:,,,/PS2Kit.App;component/Themes/Colors.Light.xaml";
    private const string HighContrastColors = "pack://application:,,,/PS2Kit.App;component/Themes/Colors.HighContrast.xaml";
    private const string Marker = "BrushText";

    /// <summary>Puts the High Contrast colours (or the light ones) in <paramref name="app"/>, replacing the colour dictionary.</summary>
    public static void Apply(ResourceDictionary app, bool highContrast)
    {
        var fresh = new ResourceDictionary { Source = new Uri(highContrast ? HighContrastColors : LightColors, UriKind.Absolute) };
        var merged = app.MergedDictionaries;
        for (var i = 0; i < merged.Count; i++)
        {
            if (!merged[i].Contains(Marker)) continue;
            merged[i] = fresh;
            return;
        }
        merged.Add(fresh);
    }

    /// <summary>Applies the colours Windows is using now, and follows Windows turning High Contrast on or off.</summary>
    public static void Attach(Application application)
    {
        Apply(application.Resources, SystemParameters.HighContrast);
        SystemParameters.StaticPropertyChanged += (_, e) => OnSystemParameterChanged(application, e.PropertyName, () => SystemParameters.HighContrast);
    }

    /// <summary>What Attach does when a Windows setting changes: only High Contrast matters, and the swap runs on the UI thread.</summary>
    public static void OnSystemParameterChanged(Application application, string? name, Func<bool> highContrast)
    {
        if (name != nameof(SystemParameters.HighContrast)) return;
        application.Dispatcher.BeginInvoke(() => Apply(application.Resources, highContrast()));
    }
}
