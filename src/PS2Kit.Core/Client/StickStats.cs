using System.Globalization;
using PS2Kit.Core.Drive;

namespace PS2Kit.Core.Client;

/// <summary>The one-line summary under the game list.</summary>
public static class StickStats
{
    private static CultureInfo Br => TextFormat.Culture;

    /// <summary>Null when there are no games.</summary>
    public static string? Line(IReadOnlyList<InstalledGame> games)
    {
        if (games.Count == 0) return null;
        var ps2 = games.Where(g => g.Storage != GameStorage.Ps1).ToList();
        var ps1 = games.Where(g => g.Storage == GameStorage.Ps1).ToList();
        var parts = new List<string>();

        if (ps2.Count > 0)
        {
            parts.Add($"PS2: {Count(ps2.Count)} ({Gb(ps2.Sum(g => g.SizeBytes))} GB)");
            AddType(parts, "DVD", ps2.Count(g => g.Storage == GameStorage.IsoDvd));
            AddType(parts, "CD", ps2.Count(g => g.Storage == GameStorage.IsoCd));
            AddType(parts, "ul", ps2.Count(g => g.Storage == GameStorage.Ul));
        }
        if (ps1.Count > 0) parts.Add($"PS1: {Count(ps1.Count)} ({Gb(ps1.Sum(g => g.SizeBytes))} GB)");
        parts.Add($"Total: {Gb(games.Sum(g => g.SizeBytes))} GB");
        return string.Join(" · ", parts);
    }

    private static void AddType(List<string> parts, string label, int n)
    {
        if (n > 0) parts.Add($"{label} {n}");
    }

    private static string Count(int n) => n == 1 ? Texts.StickStats_OneGame : TextFormat.With(Texts.StickStats_Games, n);

    private static string Gb(long bytes) => (bytes / 1073741824.0).ToString("0.0", Br);
}
