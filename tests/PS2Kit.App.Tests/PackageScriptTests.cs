using System.Text.RegularExpressions;

namespace PS2Kit.App.Tests;

public class PackageScriptTests
{
    private static string Path(params string[] parts) => System.IO.Path.Combine([AppInfoTests.RepoRoot(), .. parts]);

    [Fact]
    public void Newest_release_notes_match_the_project_version()
    {
        var version = AppInfoTests.DeclaredVersion();
        Assert.NotEmpty(version);
        var first = File.ReadLines(Path("docs", "site", "novidades.md")).First(l => l.StartsWith("## ", StringComparison.Ordinal));
        Assert.Matches(@"^##\s+" + Regex.Escape(version) + @"(\s|$)", first);
    }

    [Fact]
    public void Package_script_names_zip_and_checksum_as_agreed()
    {
        var bytes = File.ReadAllBytes(Path("scripts", "empacotar.ps1"));
        Assert.All(bytes, b => Assert.True(b < 128, "empacotar.ps1 deve ser só ASCII (PowerShell 5.1)."));
        var script = System.Text.Encoding.ASCII.GetString(bytes);
        Assert.Contains("PS2-Kit-", script);
        Assert.Contains("-win-x64.zip", script);
        Assert.Contains(".sha256", script);
        Assert.Contains("SHA256", script);
        Assert.Contains("publicar.ps1", script);
        Assert.Contains("ErrorActionPreference = 'Stop'", script);
        Assert.Contains("ZipArchiveMode", script);
        Assert.Contains("CreateEntryFromFile", script);
        Assert.Contains(".Replace('\\', '/')", script);
        Assert.DoesNotContain("CreateFromDirectory(", script);
        Assert.DoesNotContain("Compress-Archive -", script);
        Assert.Contains("-LimparSobras", script);
    }

    [Fact]
    public void Package_script_refuses_a_dirty_tree_and_two_versions_unless_forced()
    {
        var script = File.ReadAllText(Path("scripts", "empacotar.ps1"));
        Assert.Contains("[switch]$Forcar", script);
        Assert.Contains("status --porcelain", script);
        Assert.Contains("Directory.Build.props", script);
        Assert.Contains("if (-not $Forcar)", script);
    }

    [Fact]
    public void Publish_script_removes_its_temporary_folder_when_it_fails()
    {
        var script = File.ReadAllText(Path("scripts", "publicar.ps1"));
        Assert.All(script, c => Assert.True(c < 128, "publicar.ps1 deve ser só ASCII (PowerShell 5.1)."));
        Assert.Matches(@"(?s)try\s*\{.*dotnet publish.*\}\s*finally\s*\{.*Remove-Item -LiteralPath \$temp", script);
    }

    [Fact]
    public void Download_page_tells_how_to_check_the_checksum_and_about_smartscreen()
    {
        var page = File.ReadAllText(Path("docs", "site", "pagina-de-download.md"));
        Assert.Contains("Get-FileHash", page);
        Assert.Contains("SHA256", page);
        Assert.Contains(".sha256", page);
        Assert.Contains("SmartScreen", page);
        Assert.Contains("Editor desconhecido", page);
        Assert.Contains("LICENCAS.txt", page);
    }
}
