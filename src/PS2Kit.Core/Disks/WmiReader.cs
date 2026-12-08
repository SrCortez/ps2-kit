using System.Management;
using System.Runtime.Versioning;

namespace PS2Kit.Core.Disks;

/// <summary>Read-only WMI queries: properties are copied out and every WMI object is released at once.</summary>
[SupportedOSPlatform("windows")]
internal static class WmiReader
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>All objects of the query, or an exception: never a partial list.</summary>
    public static List<IReadOnlyDictionary<string, object?>> Query(string scope, string wql)
    {
        using var searcher = new ManagementObjectSearcher(scope, wql);
        searcher.Options.Timeout = Timeout;
        using var found = searcher.Get();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        foreach (var item in found)
        {
            using (item)
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in item.Properties)
                {
                    var value = property.Value;
                    // Embedded objects are not used here; release them instead of keeping them.
                    if (value is ManagementBaseObject embedded) embedded.Dispose();
                    else row[property.Name] = value;
                }
                rows.Add(row);
            }
        }
        return rows;
    }
}
