using System.Text;
using PS2Kit.Core.Games;
using PS2Kit.Core.Library;
using PS2Kit.Core.Tests.TestIso;

namespace PS2Kit.Core.Tests.Library;

public sealed class LibraryTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "ps2kit-lib-" + Guid.NewGuid().ToString("N"));
    private string Acervo => Path.Combine(_tmp, "acervo");
    private string IndexFile => Path.Combine(_tmp, "dados", "acervo.json");

    public LibraryTests() => Directory.CreateDirectory(Acervo);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private static byte[] Cnf(string code) =>
        Encoding.ASCII.GetBytes($"BOOT2 = cdrom0:\\{code};1\r\nVER = 1.00\r\n");

    private string PutIso(string relative, string code)
    {
        var built = new TestIsoBuilder().AddRootFile("SYSTEM.CNF", Cnf(code)).Build(Path.Combine(_tmp, "build"));
        var dest = Path.Combine(Acervo, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Move(built, dest);
        return dest;
    }

    private static LibraryGame G(string name) =>
        new("C:\\x\\" + name + ".iso", name, 1, DateTime.UtcNow, null, null, null);

    [Fact]
    public async Task Index_finds_isos_in_subfolders()
    {
        PutIso(Path.Combine("Até 4 GB", "a.iso"), "SLUS_203.12");
        PutIso(Path.Combine("Maiores que 4 GB", "BR", "b.ISO"), "SLES_500.01");

        var games = await new LibraryIndex(IndexFile).LoadAsync(Acervo, null, CancellationToken.None);

        Assert.Equal(2, games.Count);
        Assert.All(games, g => { Assert.NotNull(g.Code); Assert.NotNull(g.Media); Assert.Null(g.Problem); });
        Assert.Contains(games, g => g.Name == "a" && g.Code!.Value.Value == "SLUS_203.12");
        Assert.Contains(games, g => g.Name == "b" && g.Code!.Value.Value == "SLES_500.01");
    }

    [Fact]
    public async Task Index_reads_only_the_folder_itself_when_subfolders_are_unticked()
    {
        PutIso("a.iso", "SLUS_203.12");
        PutIso(Path.Combine("BR", "b.iso"), "SLES_500.01");
        var top = false;
        var index = new LibraryIndex(IndexFile) { TopFolderOnly = () => top };

        Assert.Equal(2, (await index.LoadAsync(Acervo, null, CancellationToken.None)).Count);
        top = true;
        Assert.Equal(["a"], (await index.LoadAsync(Acervo, null, CancellationToken.None)).Select(g => g.Name));
    }

    [Theory]
    [InlineData("[null]")]
    [InlineData("[{\"Name\":\"sem caminho\"}]")]
    [InlineData("[null,{\"Path\":\"\"}]")]
    public async Task Index_with_an_empty_entry_is_read_again_instead_of_breaking(string games)
    {
        var a = PutIso("a.iso", "SLUS_203.12");
        Directory.CreateDirectory(Path.GetDirectoryName(IndexFile)!);
        File.WriteAllText(IndexFile, $"{{\"Version\":1,\"LibraryFolder\":{System.Text.Json.JsonSerializer.Serialize(Acervo)},\"Games\":{games}}}");

        var loaded = await new LibraryIndex(IndexFile).LoadAsync(Acervo, null, CancellationToken.None);

        Assert.Equal("SLUS_203.12", Assert.Single(loaded).Code!.Value.Value);

        File.WriteAllText(IndexFile, $"{{\"Version\":1,\"LibraryFolder\":{System.Text.Json.JsonSerializer.Serialize(Acervo)},\"Games\":{games}}}");
        new LibraryIndex(IndexFile).MovePaths(Acervo, [new LibraryMove(a, Path.Combine(Acervo, "b.iso"))]);   // must not throw
    }

    [Fact]
    public async Task MovePaths_updates_the_index_without_reading()
    {
        var a = PutIso("a.iso", "SLUS_203.12");
        int calls = 0;
        DiscInfo Inspect(string p) { calls++; return DiscInspector.Inspect(p); }
        await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Equal(1, calls);

        var renamed = Path.Combine(Acervo, "SLUS_203.12.Novo.iso");
        File.Move(a, renamed);
        new LibraryIndex(IndexFile, Inspect).MovePaths(Acervo, [new LibraryMove(a, renamed)]);

        calls = 0;
        var games = await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Equal(0, calls);
        var game = Assert.Single(games);
        Assert.Equal(renamed, game.Path);
        Assert.Equal("SLUS_203.12.Novo", game.Name);
    }

    [Fact]
    public async Task Index_reads_again_only_new_or_changed_files()
    {
        var a = PutIso("a.iso", "SLUS_203.12");
        PutIso("b.iso", "SLUS_204.00");
        int calls = 0;
        DiscInfo Inspect(string p) { calls++; return DiscInspector.Inspect(p); }

        await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Equal(2, calls);

        calls = 0;
        await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Equal(0, calls);

        using (var fs = new FileStream(a, FileMode.Append)) fs.Write(new byte[2048]);
        calls = 0;
        var games = await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Equal(1, calls);
        Assert.Equal(2, games.Count);
    }

    [Fact]
    public async Task Unreadable_iso_is_listed_with_a_problem()
    {
        var bad = new TestIsoBuilder().AddRootFile("OTHER.TXT", Encoding.ASCII.GetBytes("x")).Build(Path.Combine(_tmp, "build"));
        File.Move(bad, Path.Combine(Acervo, "ruim.iso"));
        File.WriteAllText(Path.Combine(Acervo, "lixo.iso"), "isto nao e uma iso");

        var games = await new LibraryIndex(IndexFile).LoadAsync(Acervo, null, CancellationToken.None);

        Assert.Equal(2, games.Count);
        Assert.All(games, g => { Assert.Null(g.Code); Assert.False(string.IsNullOrWhiteSpace(g.Problem)); });

        // The problem survives the saved index.
        var again = await new LibraryIndex(IndexFile, _ => throw new InvalidOperationException("não devia reler"))
            .LoadAsync(Acervo, null, CancellationToken.None);
        Assert.All(again, g => Assert.NotNull(g.Problem));
    }

    [Fact]
    public async Task After_the_language_changes_only_the_games_with_a_problem_are_read_again()
    {
        PutIso("bom.iso", "SLUS_203.12");
        File.WriteAllText(Path.Combine(Acervo, "lixo.iso"), "isto nao e uma iso");
        await new LibraryIndex(IndexFile) { Language = () => "pt" }.LoadAsync(Acervo, null, CancellationToken.None);

        var read = new List<string>();
        var again = await new LibraryIndex(IndexFile, p => { read.Add(Path.GetFileName(p)); return DiscInspector.Inspect(p); }) { Language = () => "en" }
            .LoadAsync(Acervo, null, CancellationToken.None);

        Assert.Equal(["lixo.iso"], read);   // the good game comes from the saved index
        Assert.Equal(2, again.Count);

        read.Clear();
        await new LibraryIndex(IndexFile, p => { read.Add(Path.GetFileName(p)); return DiscInspector.Inspect(p); }) { Language = () => "en" }
            .LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Empty(read);                 // same language now: nothing is read
    }

    [Fact]
    public async Task An_index_saved_before_the_language_was_noted_counts_as_portuguese()
    {
        File.WriteAllText(Path.Combine(Acervo, "lixo.iso"), "isto nao e uma iso");
        await new LibraryIndex(IndexFile).LoadAsync(Acervo, null, CancellationToken.None);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(IndexFile))!.AsObject();
        json.Remove("Language");
        File.WriteAllText(IndexFile, json.ToJsonString());

        var read = 0;
        await new LibraryIndex(IndexFile, p => { read++; return DiscInspector.Inspect(p); }) { Language = () => "pt" }
            .LoadAsync(Acervo, null, CancellationToken.None);

        Assert.Equal(0, read);
    }

    [Fact]
    public async Task Other_library_folder_rebuilds_the_index()
    {
        PutIso("a.iso", "SLUS_203.12");
        await new LibraryIndex(IndexFile).LoadAsync(Acervo, null, CancellationToken.None);

        var other = Path.Combine(_tmp, "outro");
        Directory.CreateDirectory(other);
        File.Copy(Path.Combine(Acervo, "a.iso"), Path.Combine(other, "a.iso"));
        int calls = 0;
        var games = await new LibraryIndex(IndexFile, p => { calls++; return DiscInspector.Inspect(p); })
            .LoadAsync(other, null, CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Single(games);
        Assert.StartsWith(other, games[0].Path);
    }

    [Fact]
    public async Task Locked_file_is_read_again_on_the_next_load()
    {
        PutIso("a.iso", "SLUS_203.12");
        bool fail = true;
        DiscInfo Inspect(string p) => fail ? throw new IOException("em uso") : DiscInspector.Inspect(p);

        var first = await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Null(first.Single().Code);
        Assert.False(string.IsNullOrWhiteSpace(first.Single().Problem));

        fail = false;
        var second = await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);
        Assert.Equal("SLUS_203.12", second.Single().Code!.Value.Value);
        Assert.Null(second.Single().Problem);
    }

    [Fact]
    public async Task Unexpected_error_in_one_file_does_not_hide_the_others()
    {
        PutIso("a.iso", "SLUS_203.12");
        PutIso("b.iso", "SLUS_204.00");
        DiscInfo Inspect(string p) => Path.GetFileName(p) == "a.iso"
            ? throw new InvalidOperationException("formato inesperado")
            : DiscInspector.Inspect(p);

        var games = await new LibraryIndex(IndexFile, Inspect).LoadAsync(Acervo, null, CancellationToken.None);

        Assert.Equal(2, games.Count);
        var a = games.Single(g => g.Name == "a");
        Assert.Null(a.Code);
        Assert.Contains("copie de novo", a.Problem);
        Assert.Equal("SLUS_204.00", games.Single(g => g.Name == "b").Code!.Value.Value);
    }

    [Fact]
    public async Task Missing_library_folder_says_what_to_do()
    {
        var missing = Path.Combine(_tmp, "nao-existe");

        var ex = await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            new LibraryIndex(IndexFile).LoadAsync(missing, null, CancellationToken.None));

        Assert.Contains("Configurações", ex.Message);
        Assert.Contains(missing, ex.Message);
    }

    [Fact]
    public async Task Progress_reports_the_total()
    {
        PutIso("a.iso", "SLUS_203.12");
        PutIso("b.iso", "SLUS_204.00");
        var seen = new List<(int Done, int Total)>();

        await new LibraryIndex(IndexFile).LoadAsync(Acervo, new SyncProgress(seen.Add), CancellationToken.None);

        Assert.Equal((2, 2), seen[^1]);
    }

    private sealed class SyncProgress(Action<(int Done, int Total)> a) : IProgress<(int Done, int Total)>
    {
        public void Report((int Done, int Total) value) => a(value);
    }

    [Theory]
    [InlineData("acao", "Ação Total")]
    [InlineData("GOD", "God of War")]
    [InlineData("god war", "God of War II (USA)")]
    public void Search_ignores_accents_and_case(string q, string name)
    {
        var all = new[] { G("Ação Total"), G("God of War"), G("God of War II (USA)"), G("Gran Turismo") };

        var found = LibrarySearch.Find(all, q);

        Assert.Contains(found, g => g.Name == name);
        Assert.DoesNotContain(found, g => g.Name == "Gran Turismo");
    }

    [Fact]
    public void Search_needs_every_word()
    {
        var all = new[] { G("God of War"), G("God Hand") };

        var found = LibrarySearch.Find(all, "god hand");

        Assert.Equal(["God Hand"], found.Select(g => g.Name));
    }

    [Fact]
    public void Empty_search_lists_all_by_name()
    {
        var all = new[] { G("zeta"), G("Alfa"), G("beta") };

        Assert.Equal(["Alfa", "beta", "zeta"], LibrarySearch.Find(all, "  ").Select(g => g.Name));
    }

    [Fact]
    public void Fold_removes_accents_and_case()
    {
        Assert.Equal("acao", LibrarySearch.Fold("AÇÃO"));
    }
}
