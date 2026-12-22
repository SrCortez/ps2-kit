using System.Security.Cryptography;
using System.Text;
using PS2Kit.Core.Art;

namespace PS2Kit.Core.Tests.Art;

/// <summary>
/// Guard of <c>listas/artes-de-mods/</c> in the repository: every folder and file has its line in <c>listas/artes-de-mods.json</c>
/// and the other way round; size and SHA-256 match; each picture is a PNG that OPL shows, in the usual size of its type; nothing else
/// is there but <c>TIPO.png</c> and the <c>LEIA-ME.md</c>.
/// </summary>
public sealed class ModArtFolderTests : IDisposable
{
    private const string ReadMe = "LEIA-ME.md";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ps2kit-modfolder-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    /// <summary>What is wrong with the folder against the list, one line per problem; empty when all is right.</summary>
    internal static List<string> Problems(byte[] listJson, string folder)
    {
        var problems = new List<string>();
        if (ModArtList.TryParse(listJson) is not { } list) return ["a lista não abre"];
        if (!Directory.Exists(folder)) return ["a pasta artes-de-mods não existe"];

        using (var doc = System.Text.Json.JsonDocument.Parse(listJson))
        {
            var withArt = doc.RootElement.GetProperty("jogos").EnumerateArray().Count(j => j.TryGetProperty("artes", out _));
            if (withArt != list.Entries.Count(e => e.Art is not null)) problems.Add("linha com artes recusada pelo programa");
        }

        var byFolder = list.Entries.Where(e => e.Art is not null).GroupBy(e => e.Art!.Folder, StringComparer.Ordinal).ToList();
        foreach (var group in byFolder)
        {
            var files = group.Select(e => string.Join(";", e.Art!.Files.OrderBy(f => f.Type).Select(f => $"{f.Type}:{f.Sha256}:{f.Bytes}")))
                .Distinct().Count();
            if (files > 1) problems.Add($"{group.Key}: linhas com arquivos diferentes para a mesma pasta");
        }

        if (!File.Exists(Path.Combine(folder, ReadMe))) problems.Add("falta o LEIA-ME.md");
        problems.AddRange(Directory.EnumerateFiles(folder).Select(Path.GetFileName)
            .Where(n => !string.Equals(n, ReadMe, StringComparison.Ordinal)).Select(n => $"{n}: arquivo solto"));

        var listed = byFolder.ToDictionary(g => g.Key, g => g.First().Art!, StringComparer.Ordinal);
        foreach (var dir in Directory.EnumerateDirectories(folder))
        {
            var name = Path.GetFileName(dir);
            if (!listed.TryGetValue(name, out var art))
            {
                problems.Add($"{name}: pasta sem linha na lista");
                continue;
            }
            problems.AddRange(Directory.EnumerateDirectories(dir).Select(d => $"{name}/{Path.GetFileName(d)}: pasta dentro da pasta do mod"));
            var expected = art.Files.ToDictionary(f => $"{f.Type}.png", StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(dir))
            {
                var file = Path.GetFileName(path);
                if (!expected.TryGetValue(file, out var entry))
                {
                    problems.Add($"{name}/{file}: arquivo sem linha na lista");
                    continue;
                }
                var bytes = File.ReadAllBytes(path);
                if (bytes.LongLength != entry.Bytes) problems.Add($"{name}/{file}: tamanho diferente da lista");
                if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != entry.Sha256) problems.Add($"{name}/{file}: SHA-256 diferente da lista");
                using var stream = new MemoryStream(bytes);
                var header = ImageHeader.TryRead(stream);
                if (header is not { Kind: ImageKind.Png }) problems.Add($"{name}/{file}: não é PNG");
                else
                {
                    if (!ArtStandard.OplShows(header)) problems.Add($"{name}/{file}: o OPL não mostra (cinza ou grande demais)");
                    if ((header.Width, header.Height) != ArtStandard.SizeOf(entry.Type))
                        problems.Add($"{name}/{file}: tamanho {header.Width}x{header.Height}, o padrão é {ArtStandard.SizeOf(entry.Type)}");
                }
            }
            problems.AddRange(expected.Keys.Where(k => !File.Exists(Path.Combine(dir, k))).Select(k => $"{name}/{k}: está na lista e falta na pasta"));
        }
        problems.AddRange(listed.Keys.Where(k => !Directory.Exists(Path.Combine(folder, k))).Select(k => $"{k}: está na lista e falta a pasta"));
        return problems;
    }

    [Fact]
    public void The_folder_of_the_repository_matches_the_list()
    {
        var listas = Path.Combine(NoLiteralTextTests.RepoRoot(), "listas");
        Assert.Empty(Problems(File.ReadAllBytes(Path.Combine(listas, ModArtList.ResourceName)), Path.Combine(listas, "artes-de-mods")));
    }

    // ---- the guard itself catches what it must (the folder of the repository has no picture yet) ----

    private static readonly byte[] Cover = TestImages.Png(140, 200);

    private static byte[] List(params string[] rows) =>
        Encoding.UTF8.GetBytes($$"""{ "versao": 1, "jogos": [ {{string.Join(", ", rows)}} ] }""");

    private static string Row(string folder, params string[] files) =>
        ModOwnArtTests.Row("SLUS_999.99", "Mod " + folder, ModOwnArtTests.Arts(folder, files));

    private string Folder(params (string Path, byte[] Bytes)[] files)
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, ReadMe), "x");
        foreach (var (path, bytes) in files)
        {
            var full = Path.Combine(_root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        return _root;
    }

    [Fact]
    public void A_good_folder_passes() =>
        Assert.Empty(Problems(List(Row("mod", ModOwnArtTests.FileRow("COV", Cover))), Folder(("mod/COV.png", Cover))));

    public static TheoryData<string, string> BadFolders => new()
    {
        { "sem linha", "outro/COV.png" },
        { "arquivo sem linha", "mod/ICO.png" },
        { "solto", "COV.png" },
        { "pasta dentro", "mod/x/COV.png" },
    };

    [Theory, MemberData(nameof(BadFolders))]
    public void Something_without_a_line_is_caught(string why, string extra)
    {
        var problems = Problems(List(Row("mod", ModOwnArtTests.FileRow("COV", Cover))), Folder(("mod/COV.png", Cover), (extra, Cover)));
        Assert.True(problems.Count > 0, why);
    }

    [Fact]
    public void A_line_without_its_file_or_folder_is_caught()
    {
        var problems = Problems(List(Row("mod", ModOwnArtTests.FileRow("COV", Cover), ModOwnArtTests.FileRow("ICO", Cover)),
            Row("falta", ModOwnArtTests.FileRow("COV", Cover))), Folder(("mod/COV.png", Cover)));
        Assert.Contains("mod/ICO.png: está na lista e falta na pasta", problems);
        Assert.Contains("falta: está na lista e falta a pasta", problems);
    }

    public static TheoryData<string, byte[]> BadPictures => new()
    {
        { "SHA-256 diferente da lista", TestImages.Png(140, 200, 8, PngColor.Rgb) },
        { "não é PNG", TestImages.Jpeg(140, 200).Concat(new byte[Cover.Length - TestImages.Jpeg(140, 200).Length]).ToArray() },
    };

    [Theory, MemberData(nameof(BadPictures))]
    public void A_picture_that_is_not_the_one_listed_is_caught(string problem, byte[] bytes)
    {
        var problems = Problems(List(Row("mod", ModOwnArtTests.FileRow("COV", Cover))), Folder(("mod/COV.png", bytes)));
        Assert.Contains(problems, p => p.Contains(problem));
    }

    [Theory]
    [InlineData("o OPL não mostra", PngColor.Gray, 140, 200)]
    [InlineData("o padrão é", PngColor.Palette, 141, 200)]
    public void A_picture_that_is_listed_but_not_right_for_OPL_is_caught(string problem, PngColor color, int width, int height)
    {
        var picture = TestImages.Png(width, height, 8, color);
        var problems = Problems(List(Row("mod", ModOwnArtTests.FileRow("COV", picture))), Folder(("mod/COV.png", picture)));
        Assert.Contains(problems, p => p.Contains(problem));
    }

    [Fact]
    public void Two_lines_of_one_folder_must_list_the_same_files()
    {
        var problems = Problems(List(Row("mod", ModOwnArtTests.FileRow("COV", Cover)),
            ModOwnArtTests.Row("SLUS_999.98", "Outro", ModOwnArtTests.Arts("mod", ModOwnArtTests.FileRow("COV", TestImages.Png(140, 200, 8, PngColor.Rgb))))),
            Folder(("mod/COV.png", Cover)));
        Assert.Contains("mod: linhas com arquivos diferentes para a mesma pasta", problems);
    }
}
