using System.Text.RegularExpressions;
using PS2Kit.App.Errors;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Tests;

public sealed class AppInfoTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps2kit-appinfo-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrado.");
    }

    /// <summary>The one place where the version is written: <c>Directory.Build.props</c>, at the repository root.</summary>
    internal static string DeclaredVersion()
    {
        var props = File.ReadAllText(Path.Combine(RepoRoot(), "Directory.Build.props"));
        return Regex.Match(props, @"<Version>([^<]+)</Version>").Groups[1].Value.Trim();
    }

    [Fact]
    public void Version_matches_the_one_declared_for_the_whole_repository()
    {
        var declared = DeclaredVersion();
        Assert.NotEmpty(declared);
        Assert.Equal(declared, AppInfo.Version);
        Assert.DoesNotContain('+', AppInfo.Version);
    }

    [Fact]
    public void Core_carries_the_same_version_as_the_app()
    {
        // The HTTP User-Agent is built from the Core assembly version (HttpSource).
        Assert.Equal(AppInfo.Version, typeof(PS2Kit.Core.About.Credits).Assembly.GetName().Version?.ToString(3));
    }

    [Fact]
    public void No_project_declares_a_version_of_its_own()
    {
        var sep = Path.DirectorySeparatorChar;
        var projects = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{sep}obj{sep}"));
        Assert.All(projects, p => Assert.DoesNotContain("<Version>", File.ReadAllText(p)));
    }

    [Fact]
    public void Error_log_and_copied_details_carry_the_version()
    {
        var info = new ErrorInfo("O que houve", "A salvo", "Fazer", "Detalhes");
        new ErrorLog(_dir).Write(info, null);
        Assert.Contains($"Version: {AppInfo.Version}", File.ReadAllText(Path.Combine(_dir, "erros.log")));
        Assert.Contains($"Versão: {AppInfo.Version}", new ErrorViewModel(info, @"C:\log").CopyText);
    }
}
