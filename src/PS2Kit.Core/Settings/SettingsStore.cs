using System.Text.Json;

namespace PS2Kit.Core.Settings;

/// <summary>Reads and writes the program settings file. A missing or unreadable file means default settings.</summary>
public sealed class SettingsStore(string file)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(file)) return new AppSettings(null);
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new AppSettings(null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings(null);
        }
    }

    public void Save(AppSettings s)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(file));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
        File.Move(tmp, file, overwrite: true);
    }
}
