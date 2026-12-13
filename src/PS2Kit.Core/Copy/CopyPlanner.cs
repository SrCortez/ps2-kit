using System.Globalization;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ul;

namespace PS2Kit.Core.Copy;

public enum CopyMode { WholeIso, Ul, Zso }

public static class CopyPlanner
{
    public const long Fat32MaxFileBytes = 4_294_967_295;
    public const long SpareBytes = 16L * 1024 * 1024;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static CopyMode Choose(DriveTarget target, DiscInfo disc, bool userWantsOldOpl, bool userWantsZso = false)
    {
        if (userWantsOldOpl) return CopyMode.Ul;
        if (userWantsZso) return CopyMode.Zso;
        if (target.FileSystem == TargetFileSystem.Fat32 && disc.SizeBytes > Fat32MaxFileBytes) return CopyMode.Ul;
        return CopyMode.WholeIso;
    }

    /// <summary>
    /// Null when the copy can proceed; otherwise a pt-BR explanation. Only the exact final file name
    /// (code + title) counts as a collision, so patches that share a game code can coexist under different titles.
    /// In Zso mode the space is the worst case (as for an ISO; the file itself when the source is already a .zso) and a FAT32 stick is not refused here: the writer stops
    /// by itself if the compressed file would pass 4 GiB - 1.
    /// In Ul mode a code already in ul.cfg is refused (a real collision for ul).
    /// "GB" in messages means GiB (1024^3), like Windows Explorer.
    /// </summary>
    public static string? WhyCannotCopy(DriveTarget target, DiscInfo disc, CopyMode mode, string title)
    {
        // Colisões primeiro: "este jogo já está no pendrive" é mais útil do que "falta espaço" para
        // um jogo que já foi gravado (achado no teste em pendrive real de 01/12/2026).
        var collision = WhyCollides(target, disc, mode, title);
        if (collision is not null) return collision;

        long needed = BytesToWrite(disc, mode) + SpareBytes;
        if (target.FreeBytes < needed)
            return $"Falta espaço: o jogo precisa de {Gb(needed)} GB e o pendrive tem {Gb(target.FreeBytes)} GB livres. Libere espaço ou escolha outro pendrive.";

        if (mode == CopyMode.WholeIso && target.FileSystem == TargetFileSystem.Fat32 && disc.SizeBytes > Fat32MaxFileBytes)
            return "Este jogo tem mais de 4 GB e o pendrive é FAT32, que não aceita arquivos desse tamanho. " +
                   "Ligue a opção \"OPL antigo (partir jogos)\" para gravar o jogo em partes, ou use um pendrive exFAT.";
        return null;
    }

    /// <summary>
    /// Most bytes the copy writes: a .zso copied as ZSO goes as it is, so it takes its own size and not the size of the ISO
    /// inside; everything else takes at most the ISO.
    /// </summary>
    private static long BytesToWrite(DiscInfo disc, CopyMode mode)
    {
        if (mode != CopyMode.Zso || GameSource.KindOf(disc.IsoPath) != SourceKind.Zso) return disc.SizeBytes;
        try { return new FileInfo(disc.IsoPath).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return disc.SizeBytes; }
    }

    private static string? WhyCollides(DriveTarget target, DiscInfo disc, CopyMode mode, string title)
    {
        if (mode is CopyMode.WholeIso or CopyMode.Zso)
        {
            var dest = target.GamePath(disc, title, mode);
            if (File.Exists(dest))
                return "Já existe um arquivo com este nome no pendrive. Escolha outro nome para o jogo ou apague a cópia antiga.";
        }
        else
        {
            try
            {
                if (UlCfgFile.Contains(target.Root, disc.Code))
                    return "Já existe um jogo com este código gravado em partes (ul.cfg) no pendrive. Remova-o antes de gravar de novo.";
                if (UlCfgFile.FindOrphanParts(target.Root, disc.Code).Count > 0)
                    return "Ficaram no pendrive partes deste jogo de uma cópia interrompida (arquivos ul sem registro no ul.cfg). " +
                           "Clique em Atualizar e aceite apagar essas sobras antes de gravar de novo.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return UlCfgUnreadable;
            }
        }
        return null;
    }

    public const string UlCfgUnreadable =
        "O ul.cfg do pendrive está em uso por outro programa ou não pode ser lido. Feche o programa que está usando o pendrive e clique em Atualizar.";

    private static string Gb(long bytes) =>
        (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", PtBr);
}
