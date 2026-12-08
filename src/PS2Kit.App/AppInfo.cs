using System.Reflection;
using System.Text;

namespace PS2Kit.App;

/// <summary>The program version and the licenses text that travels inside the program.</summary>
public static class AppInfo
{
    private const string LicensesResource = "PS2Kit.App.LICENCAS.txt";

    /// <summary>The version without the build metadata the SDK appends after '+'.</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>The embedded copy of <c>docs/portatil/LICENCAS.txt</c>, read as UTF-8.</summary>
    public static string LicensesText()
    {
        var assembly = typeof(AppInfo).Assembly;
        using var stream = assembly.GetManifestResourceStream(LicensesResource)
            ?? throw new InvalidOperationException($"Embedded resource {LicensesResource} is missing.");
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string ReadVersion()
    {
        var assembly = typeof(AppInfo).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }
        var v = assembly.GetName().Version;
        return v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
    }
}
