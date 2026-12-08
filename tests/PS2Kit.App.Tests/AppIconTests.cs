namespace PS2Kit.App.Tests;

public class AppIconTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrada acima da pasta dos testes.");
    }

    [Fact]
    public void Ico_HasAllSizes()
    {
        var bytes = File.ReadAllBytes(Path.Combine(RepoRoot(), "src", "PS2Kit.App", "Assets", "ps2kit.ico"));
        Assert.Equal(0, BitConverter.ToUInt16(bytes, 0));
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 2));
        int count = BitConverter.ToUInt16(bytes, 4);
        var sizes = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + i * 16;
            int w = bytes[entry] == 0 ? 256 : bytes[entry];
            int h = bytes[entry + 1] == 0 ? 256 : bytes[entry + 1];
            Assert.Equal(w, h);
            sizes.Add(w);
            uint size = BitConverter.ToUInt32(bytes, entry + 8);
            uint offset = BitConverter.ToUInt32(bytes, entry + 12);
            Assert.True(offset + size <= bytes.Length);
        }
        foreach (var expected in new[] { 16, 24, 32, 48, 256 })
            Assert.Contains(expected, sizes);
    }

    [Fact]
    public void Csproj_HasApplicationIcon()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "src", "PS2Kit.App", "PS2Kit.App.csproj"));
        Assert.Contains(@"<ApplicationIcon>Assets\ps2kit.ico</ApplicationIcon>", text);
    }
}
