using PS2Kit.Core.Cache;

namespace PS2Kit.Core.Tests.Games;

public class AppPathsTests
{
    [Fact]
    public void Env_var_overrides_cache_dir()
    {
        var path = Path.Combine(Path.GetTempPath(), "ps2kit-env-test");
        Assert.Equal(path, AppPaths.ResolveCacheDir(path));
    }

    [Fact]
    public void Default_cache_dir_is_next_to_the_program()
    {
        var dir = AppPaths.ResolveCacheDir(null);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "dados", "cache"), dir);
    }

    [Fact]
    public void Data_lives_next_to_the_program_when_it_can_be_written()
    {
        var dir = Directory.CreateTempSubdirectory("ps2kit-portatil-").FullName;
        try
        {
            var cache = AppPaths.ResolveDefault(dir);
            Assert.Equal(Path.Combine(dir, "dados", "cache"), cache);
            Assert.Empty(Directory.GetFiles(cache));   // the write probe leaves nothing behind
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Falls_back_to_the_user_profile_when_the_program_folder_cannot_be_written()
    {
        var dir = Directory.CreateTempSubdirectory("ps2kit-portatil-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "dados"), "um arquivo no lugar da pasta impede a escrita");
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Assert.Equal(Path.Combine(local, "PS2Kit", "cache"), AppPaths.ResolveDefault(dir));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
