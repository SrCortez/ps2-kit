using PS2Kit.Core.Settings;

namespace PS2Kit.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-set-" + Guid.NewGuid().ToString("N"));
    public SettingsStoreTests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    [Fact]
    public void Settings_survive_a_new_store()
    {
        var file = Path.Combine(_tmp, "sub", "configuracoes.json");
        new SettingsStore(file).Save(new AppSettings("X:\\Acervo"));

        Assert.Equal("X:\\Acervo", new SettingsStore(file).Load().LibraryFolder);
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public void Network_library_survives_a_new_store_and_any_other_change()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        var folder = new PS2Kit.Core.Sharing.NetworkFolder(@"D:\PS2Rede", @"\\?\Volume{1}\");
        new SettingsStore(file).Save(new AppSettings("X:\\Acervo") { NetworkFolder = folder });
        var store = new SettingsStore(file);
        store.Save(store.Load() with { Ps1Folder = "Y:\\PS1" });

        Assert.Equal(folder, new SettingsStore(file).Load().NetworkFolder);
    }

    [Fact]
    public void Old_settings_file_has_no_network_library()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        File.WriteAllText(file, "{\"LibraryFolder\":\"X:\\\\Acervo\"}");
        Assert.Null(new SettingsStore(file).Load().NetworkFolder);
    }

    [Fact]
    public void Old_settings_file_without_the_language_still_loads()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        File.WriteAllText(file, "{\"LibraryFolder\":\"X:\\\\Acervo\",\"NewestApps\":true}");
        var loaded = new SettingsStore(file).Load();
        Assert.Null(loaded.Language);
        Assert.Equal(("X:\\Acervo", true), (loaded.LibraryFolder, loaded.NewestApps));
    }

    [Fact]
    public void Language_survives_a_new_store_and_any_other_change()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        new SettingsStore(file).Save(new AppSettings("X:\\Acervo") { Language = "en" });
        var store = new SettingsStore(file);
        store.Save(store.Load() with { Ps1Folder = "Y:\\PS1" });
        Assert.Equal("en", new SettingsStore(file).Load().Language);
    }

    [Fact]
    public void Corrupt_settings_file_gives_defaults()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        File.WriteAllText(file, "{{{");

        Assert.Null(new SettingsStore(file).Load().LibraryFolder);
    }

    [Fact]
    public void Missing_settings_file_gives_defaults()
    {
        Assert.Null(new SettingsStore(Path.Combine(_tmp, "nao-existe.json")).Load().LibraryFolder);
    }

    [Fact]
    public void OldSettingsFileLoadsWithNullPs1()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        File.WriteAllText(file, "{ \"LibraryFolder\": \"X:/Acervo\" }");

        var loaded = new SettingsStore(file).Load();

        Assert.Equal("X:/Acervo", loaded.LibraryFolder);
        Assert.Null(loaded.Ps1Folder);
    }

    [Fact]
    public void Ps1FolderSaved()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        new SettingsStore(file).Save(new AppSettings("X:/Acervo", "X:/PS1"));

        Assert.Equal("X:/PS1", new SettingsStore(file).Load().Ps1Folder);
    }

    [Fact]
    public void Old_settings_file_checks_app_updates_by_default()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        File.WriteAllText(file, "{ \"LibraryFolder\": \"X:\\\\Acervo\" }");

        var loaded = new SettingsStore(file).Load();

        Assert.Equal("X:\\Acervo", loaded.LibraryFolder);
        Assert.True(loaded.CheckAppUpdates);
        Assert.True(new SettingsStore(Path.Combine(_tmp, "nada.json")).Load().CheckAppUpdates);
    }

    [Fact]
    public void Turning_the_check_off_survives()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        new SettingsStore(file).Save(new AppSettings(null, null, false));
        Assert.False(new SettingsStore(file).Load().CheckAppUpdates);
    }

    [Fact]
    public void Old_settings_file_without_the_newest_apps_field_means_the_tested_versions()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        File.WriteAllText(file, "{ \"LibraryFolder\": \"X:\\\\Acervo\", \"Ps1Folder\": null, \"CheckAppUpdates\": true }");

        var loaded = new SettingsStore(file).Load();

        Assert.False(loaded.NewestApps);
        Assert.True(loaded.CheckProgramUpdates);
        Assert.True(loaded.CheckAppUpdates);
        Assert.False(new SettingsStore(Path.Combine(_tmp, "nada.json")).Load().NewestApps);
    }

    [Fact]
    public void Choosing_the_newest_apps_survives_and_keeps_the_rest()
    {
        var file = Path.Combine(_tmp, "configuracoes.json");
        new SettingsStore(file).Save(new AppSettings("X:\\Acervo", null, false) with { NewestApps = true });

        var loaded = new SettingsStore(file).Load();

        Assert.True(loaded.NewestApps);
        Assert.False(loaded.CheckAppUpdates);
        Assert.Equal("X:\\Acervo", loaded.LibraryFolder);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]    // the tested versions are fixed in the program: nothing to look for when the tab opens
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Opening_the_apps_tab_looks_for_versions_only_with_the_newest_wanted(bool check, bool newest, bool expected)
    {
        Assert.Equal(expected, new AppSettings(null, null, check, newest).ChecksAppsOnOpen());
    }
}
