using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Ul;

/// <summary>Copies a game already split in "ul" parts from one drive/folder to another, optionally under a new name.</summary>
public static class UlPartsCopier
{
    /// <summary>
    /// Copies the parts of <paramref name="source"/> (found in <paramref name="sourceRoot"/>) to <paramref name="driveRoot"/>
    /// named after <paramref name="newName"/>. Every part is written as <c>.part</c>; only after the last one is done are
    /// they all renamed, and only then is the ul.cfg record added. Refuses like <see cref="CopyPlanner"/> (code already in
    /// ul.cfg, orphan parts). Error or cancellation deletes what this copy created and leaves ul.cfg untouched.
    /// <paramref name="expectedSha256"/> (one per part, in order) is checked when given.
    /// </summary>
    public static async Task<CopyResult> CopyAsync(string sourceRoot, UlEntry source, string newName, string driveRoot,
        IReadOnlyList<string>? expectedSha256, IProgress<CopyProgress>? progress, CancellationToken ct)
    {
        var entry = new UlEntry(newName, source.Code, source.Parts, source.Media);
        if (expectedSha256 is not null && expectedSha256.Count != source.Parts)
            throw new ArgumentException("A lista de somas não tem uma soma por parte do jogo.", nameof(expectedSha256));

        if (UlCfgFile.Contains(driveRoot, source.Code))
            throw new InvalidOperationException("Já existe um jogo com este código gravado em partes (ul.cfg) no pendrive. Remova-o antes de gravar de novo.");
        if (UlCfgFile.FindOrphanParts(driveRoot, source.Code).Count > 0)
            throw new InvalidOperationException("Ficaram no pendrive partes deste jogo de uma cópia interrompida (arquivos ul sem registro no ul.cfg). Clique em Atualizar e aceite apagar essas sobras antes de gravar de novo.");

        var sizes = new long[source.Parts];
        long total = 0;
        for (int i = 0; i < source.Parts; i++)
        {
            var from = Path.Combine(sourceRoot, source.PartFileName(i));
            if (!File.Exists(from))
                throw new FileNotFoundException($"Falta a parte {i + 1} de {source.Parts} do jogo: {source.PartFileName(i)}. Confira a pasta do backup.", from);
            sizes[i] = new FileInfo(from).Length;
            total += sizes[i];
            if (File.Exists(Path.Combine(driveRoot, entry.PartFileName(i))))
                throw new InvalidOperationException("Já existe um jogo com este código no pendrive. Remova-o antes de gravar de novo.");
        }

        var created = new List<string>();   // every path this run may have created (.part or final)
        try
        {
            long before = 0;
            for (int i = 0; i < source.Parts; i++)
            {
                var from = Path.Combine(sourceRoot, source.PartFileName(i));
                var tmp = Path.Combine(driveRoot, entry.PartFileName(i)) + ".part";
                created.Add(tmp);
                var partProgress = progress is null ? null : new Offset(progress, before, total);
                var sha = await GameCopier.CopyBytesAsync(from, tmp, sizes[i], partProgress, "Copiando o jogo", ct);
                if (expectedSha256 is not null && !string.Equals(sha, expectedSha256[i], StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(
                        $"A cópia deste jogo no backup não confere com a original. O jogo não foi gravado; o backup continua na pasta {sourceRoot}.");
                before += sizes[i];
            }

            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < source.Parts; i++)
            {
                var finalPath = Path.Combine(driveRoot, entry.PartFileName(i));
                var tmp = finalPath + ".part";
                File.Move(tmp, finalPath);
                created.Remove(tmp);
                created.Add(finalPath);
            }
            UlCfgFile.Add(driveRoot, entry);
        }
        catch
        {
            foreach (var path in created)
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
            }
            throw;
        }

        string? warning = null;
        for (int i = 0; i < entry.Parts && warning is null; i++)
        {
            if (SafeExtents(Path.Combine(driveRoot, entry.PartFileName(i))) > 1) warning = GameCopier.FragmentedWarning;
        }
        return new CopyResult(Path.Combine(driveRoot, UlCfgFile.FileName), warning);
    }

    private static int SafeExtents(string path)
    {
        try { return FragmentationChecker.CountExtents(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private sealed class Offset(IProgress<CopyProgress> inner, long before, long total) : IProgress<CopyProgress>
    {
        public void Report(CopyProgress p) => inner.Report(p with { BytesDone = before + p.BytesDone, BytesTotal = total });
    }
}
