using System.Globalization;

namespace PS2Kit.App;

/// <summary>Sizes and speeds as Brazilian users read them ("2,5 GB", "12,5 MB/s"). GB and MB are 1024-based, like Windows Explorer.</summary>
public static class Format
{
    private const double Mib = 1024.0 * 1024;
    private const double Gib = Mib * 1024;

    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Speed(double bytesPerSecond) => (bytesPerSecond / Mib).ToString("0.0", PtBr) + " MB/s";

    /// <summary>"1 jogo", "3 jogos".</summary>
    public static string Games(int count) =>
        count == 1 ? Strings.Count_GameOne : string.Format(PtBr, Strings.Count_GameMany, count);

    /// <summary>"1 backup", "3 backups".</summary>
    public static string Backups(int count) =>
        count == 1 ? Strings.Count_BackupOne : string.Format(PtBr, Strings.Count_BackupMany, count);

    public static string Size(long bytes) => bytes >= Gib
        ? (bytes / Gib).ToString("0.0", PtBr) + " GB"
        : (bytes / Mib).ToString("0", PtBr) + " MB";
}
