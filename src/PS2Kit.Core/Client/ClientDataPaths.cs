using PS2Kit.Core.Cache;

namespace PS2Kit.Core.Client;

/// <summary>Files the "Atualizar pendrive" screen keeps inside the <c>dados</c> folder.</summary>
public sealed record ClientDataPaths(string DataDir)
{
    public string Settings => Path.Combine(DataDir, "configuracoes.json");
    public string LibraryIndex => Path.Combine(DataDir, "acervo.json");
    public string Ps1LibraryIndex => Path.Combine(DataDir, "acervo-ps1.json");
    public string LibraryRenames => Path.Combine(DataDir, "organizacao-acervo.json");
    public string LibraryConversions => Path.Combine(DataDir, "conversao-acervo.json");
    public string LibraryCopies => Path.Combine(DataDir, "conferencia-acervo.json");
    public string Job => Path.Combine(DataDir, "trabalho-pendrive.json");
    public string Backups => Path.Combine(DataDir, "backups.json");

    public static ClientDataPaths Default => new(AppPaths.DataDir);
}
