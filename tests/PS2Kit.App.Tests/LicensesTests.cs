using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PS2Kit.App.Tests;

public class LicensesTests
{
    private static string LicensesPath() => Path.Combine(AppInfoTests.RepoRoot(), "docs", "portatil", "LICENCAS.txt");

    [Fact]
    public void Licenses_cover_every_package_used()
    {
        var licenses = File.ReadAllText(LicensesPath());
        var sep = Path.DirectorySeparatorChar;
        var projects = Directory.GetFiles(Path.Combine(AppInfoTests.RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{sep}obj{sep}"));
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in projects)
        {
            foreach (var reference in XDocument.Load(project).Descendants("PackageReference"))
            {
                var name = reference.Attribute("Include")?.Value;
                var version = reference.Attribute("Version")?.Value ?? reference.Element("Version")?.Value;
                Assert.False(string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version), $"PackageReference sem nome ou versão em {project}.");
                found.Add(name!);
                // Name and version must appear together, so a version of another package does not satisfy the check.
                Assert.True(Regex.IsMatch(licenses, Regex.Escape(name!) + @"\s+" + Regex.Escape(version!)),
                    $"LICENCAS.txt não cita {name} {version}.");
            }
        }
        Assert.Superset(new HashSet<string> { "CommunityToolkit.Mvvm", "SharpCompress", "System.Management" }, found);
    }

    [Fact]
    public void Embedded_licenses_equal_the_distributed_file()
    {
        Assert.Equal(File.ReadAllText(LicensesPath()), AppInfo.LicensesText());
    }
}
