using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;

namespace PS2Kit.Core.GameConfig;

/// <summary>Lists and creates the virtual memory cards in the <c>VMC</c> folder of the stick.</summary>
/// <param name="countExtents">How many pieces a file is stored in on the disk (1 = contiguous); <c>FragmentationChecker.CountExtents</c> in the app.</param>
public sealed class VmcStore(Func<string, int> countExtents)
{
    public const string FragmentedText = "O pendrive está fragmentado e o OPL não usaria este memory card. Libere espaço ou formate o pendrive e tente de novo.";
    public const string ExistsText = "Já existe um memory card com este nome no pendrive. Escolha-o na lista ou use outro nome.";
    public const string ExFatText = "Em pendrive exFAT o memory card virtual pode não funcionar; se o OPL reclamar, use um pendrive em FAT32.";
    public const string CreateFailedText = "Não deu para criar o memory card. Confira se o pendrive está conectado e com espaço livre e tente de novo.";

    private const string FolderName = "VMC";
    private const int MaxNameLength = 31;

    /// <summary>The cards in <c>VMC</c>, by name. A missing folder means none.</summary>
    public IReadOnlyList<VmcEntry> List(string root)
    {
        var dir = Path.Combine(root, FolderName);
        if (!Directory.Exists(dir)) return [];
        var result = new List<VmcEntry>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.bin"))
            {
                if (!file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) continue;   // 8.3 matching can be loose
                var info = VmcImage.Read(file);
                var size = info?.SizeMb ?? (int)Math.Min(int.MaxValue, new FileInfo(file).Length / 1048576);
                result.Add(new VmcEntry(Path.GetFileNameWithoutExtension(file), size, info is not null, Fragmented(file)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the stick went away: show what was read */ }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private bool Fragmented(string file)
    {
        try { return countExtents(file) > 1; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Null when <paramref name="name"/> can be a card name (at most 31 plain characters, safe as a file name); otherwise what to tell the user.</summary>
    public static string? NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Escreva um nome para o memory card.";
        if (name.Length > MaxNameLength) return "O nome do memory card pode ter no máximo 31 caracteres. Use um nome mais curto.";
        if (name.Any(c => c is < ' ' or > '~'))
            return "Use só letras sem acento, números e símbolos simples no nome do memory card.";
        if (name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0)
            return "O nome do memory card não pode ter os símbolos \\ / : * ? \" < > |. Escolha outro nome.";
        if (name[0] == ' ' || name[^1] == ' ') return "O nome do memory card não pode começar nem terminar com espaço.";
        if (name[^1] == '.') return "O nome do memory card não pode terminar com ponto.";
        if (AppNames.IsReserved(name)) return "Este nome é reservado pelo Windows. Escolha outro nome para o memory card.";
        return null;
    }

    /// <summary>
    /// Creates <c>VMC/&lt;name&gt;.bin</c> (written to a <c>.part</c> file and renamed). Throws <see cref="ArgumentException"/> for a bad name or size,
    /// <see cref="InvalidOperationException"/> when the card exists, and <see cref="StickEditException"/> (message ready to show) for the stick or disk.
    /// </summary>
    public async Task<VmcEntry> CreateAsync(string root, string name, int sizeMb, CancellationToken ct)
    {
        if (NameProblem(name) is { } problem) throw new ArgumentException(problem, nameof(name));
        if (Array.IndexOf(VmcImage.Sizes, sizeMb) < 0)
            throw new ArgumentException("Escolha um destes tamanhos: 8, 16, 32 ou 64 MB.", nameof(sizeMb));
        if (!Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);

        var dir = Path.Combine(root, FolderName);
        var path = Path.Combine(dir, name + ".bin");
        var part = path + ".part";
        var moved = false;
        try
        {
            Directory.CreateDirectory(dir);
            if (File.Exists(path)) throw new InvalidOperationException(ExistsText);
            await using (var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.SequentialScan))
                await VmcImage.WriteAsync(fs, sizeMb, DateTime.UtcNow, ct);
            File.Move(part, path);
            moved = true;
            if (countExtents(path) > 1)
            {
                TryDelete(path);
                throw new StickEditException(FragmentedText);
            }
            var info = VmcImage.Read(path) ?? throw new IOException("The card just written does not read back.");
            return new VmcEntry(info.Name, info.SizeMb, true, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(part);
            if (moved) TryDelete(path);
            if (!Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
            throw new StickEditException(CreateFailedText);
        }
        catch (Exception ex)
        {
            TryDelete(part);   // cancelled, or one of our own exceptions
            if (moved && ex is not StickEditException) TryDelete(path);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* nothing more to do */ }
    }
}
