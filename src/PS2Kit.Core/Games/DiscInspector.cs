using System.Text;
using PS2Kit.Core.Iso;
using PS2Kit.Core.Zso;

namespace PS2Kit.Core.Games;

public enum DiscMedia { CD = 0x12, DVD = 0x14 }

public sealed record DiscInfo(GameCode Code, DiscMedia Media, long SizeBytes, bool BootElfFound, string IsoPath,
    SourceKind Source = SourceKind.Iso, bool HasAudio = false);

public sealed class NotPs2GameException(string message) : Exception(message);

/// <summary>Identifies a PS2 game from its ISO9660 image (never via UDF).</summary>
public static class DiscInspector
{
    private const long CdMaxBytes = 734_003_200; // 700 MiB

    public static DiscInfo Inspect(string isoPath)
    {
        // A .zso can also fail while it is read (a damaged block), not only when it is opened.
        try { return InspectCore(isoPath); }
        catch (InvalidZsoException e) { throw new InvalidIsoException(e.Message); }
        catch (Exception e) when (e is InvalidIsoException or InvalidDataException or EndOfStreamException
                                  && GameSource.KindOf(isoPath) == SourceKind.BinCue)
        {
            // The image could not be read through: when the .bin itself shows why, that is what the user needs to know.
            if (BinCueSource.Resolve(isoPath).Problem is { } problem) throw new InvalidIsoException(problem);
            throw;
        }
    }

    private static DiscInfo InspectCore(string isoPath)
    {
        var stream = OpenStream(isoPath);
        long size = stream.Length;
        Iso9660Reader reader;
        try { reader = Iso9660Reader.Open(stream); }
        catch { stream.Dispose(); throw; }
        using var _ = reader;
        var bytes = reader.ReadRootFile("SYSTEM.CNF", Iso9660Reader.MaxSystemCnfBytes)
            ?? throw new NotPs2GameException("Não achei o SYSTEM.CNF: esta ISO não parece ser de um jogo de PS2.");
        var text = Encoding.UTF8.GetString(bytes);

        var path = SystemCnf.ParseBoot2Path(text);
        var code = SystemCnf.ParseBoot2(text);
        if (path is null || code is null)
        {
            if (SystemCnf.HasPs1Boot(text))
                throw new NotPs2GameException("Este arquivo é um jogo de PS1, não de PS2. Jogos de PS1 entram pela tela Atualizar pendrive.");
            throw new NotPs2GameException(
                "O SYSTEM.CNF desta ISO não tem uma linha BOOT2 com o código do jogo (como SLUS_203.12). " +
                "Confira se a ISO é de PS2 e não está corrompida; se for, renomeie o arquivo com o código manualmente.");
        }

        var kind = GameSource.KindOf(isoPath);
        var image = kind == SourceKind.BinCue ? BinCueSource.Resolve(isoPath) : null;
        // Only now: for a PS1 game, "it is PS1" (above) helps more than what is wrong with its .bin.
        if (image?.Problem is { } unusable) throw new InvalidIsoException(unusable);
        return new DiscInfo(code.Value, size <= CdMaxBytes ? DiscMedia.CD : DiscMedia.DVD, size,
            reader.FileExistsByPath(path), isoPath, kind, image?.HasAudio == true);
    }

    private static Stream OpenStream(string path)
    {
        return GameSource.OpenIso(path);
    }
}
