namespace PS2Kit.Core.Disks;

/// <summary>Decides which disks may ever be formatted. Anything unknown is a refusal.</summary>
public static class DiskPolicy
{
    public const long MaxSizeBytes = 2_199_023_255_552;

    // MSFT_Disk.BusType
    private const int Usb = 7;
    private const int Sd = 12;
    private const int Mmc = 13;
    private const int FileBackedVirtual = 15;

    /// <summary>Why the disk cannot be formatted, in words for the user; null when it can.</summary>
    public static string? WhyNot(DiskInfo d, ProtectedPaths p) => WhyNot(d, p, allowVirtual: false);

    /// <summary><paramref name="allowVirtual"/> exists only for tests that format a VHD they created.</summary>
    internal static string? WhyNot(DiskInfo d, ProtectedPaths p, bool allowVirtual)
    {
        if (p.Unresolved is not null)
            return $"Por segurança, nenhum disco pode ser formatado agora: não consegui confirmar em que disco está \"{p.Unresolved}\". " +
                   "Se o PS2 Kit foi aberto de uma pasta de rede, copie a pasta do PS2 Kit para o PC e abra por lá. " +
                   "Se já está no PC, reinicie o computador e tente de novo.";

        if (d.BusType is not (Usb or Sd or Mmc) && !(allowVirtual && d.BusType is FileBackedVirtual))
            return "Este disco não é um pendrive, HD externo USB ou cartão de memória. " +
                   "O PS2 Kit nunca formata discos internos. Conecte o pendrive e escolha ele na lista.";

        // Before the next rule, which would blame Windows for what is only a failed reading.
        if (d.PartitionsUnread)
            return "O Windows não deixou ler as partições deste disco, então não dá para saber o que há nele. " +
                   "Desconecte, conecte de novo e atualize a lista. Se o aviso continuar, reinicie o computador ou tente outra porta USB.";

        if (d.IsSystem is not false || d.IsBoot is not false)
            return "O Windows usa este disco para ligar o computador, ou não informou se usa. Escolha outro pendrive.";

        if (d.SizeBytes <= 0)
            return "Não há cartão nem pendrive com espaço legível aqui. Coloque o cartão no leitor, ou desconecte e conecte o pendrive, e atualize a lista.";

        if (d.SizeBytes > MaxSizeBytes)
            return "Este disco tem mais de 2 TB, e o formato usado pelo PS2 só vai até 2 TB. Use um disco de até 2 TB.";

        if (d.IsReadOnly is not false)
            return "Este disco está protegido contra gravação, ou o Windows não informou se está. " +
                   "Se houver uma trava no cartão ou no pendrive, destrave, conecte de novo e atualize a lista.";

        if (string.IsNullOrWhiteSpace(d.Serial) && string.IsNullOrWhiteSpace(d.UniqueId))
            return "Este disco não informa nenhuma identificação, então não dá para garantir que será o mesmo na hora de formatar. " +
                   "Conecte em outra porta USB ou use outro pendrive.";

        if (d.LogicalSectorSize is not (512 or 4096))
            return "Este disco usa um tamanho de setor que o PS2 Kit não conhece, ou o Windows não informou qual é. " +
                   "Desconecte, conecte de novo e atualize a lista. Se o aviso continuar, use outro pendrive.";

        return WhyNotVolumes(d, p);
    }

    /// <summary>The disk holds a folder the user chose, or a stick backup still needed. See <see cref="ProtectedPaths.UserRoots"/>.</summary>
    public const string UserData =
        "Este disco guarda a sua pasta de jogos (ou um backup de pendrive que ainda não voltou). " +
        "Se quer mesmo formatá-lo, troque a pasta nas Configurações antes.";

    private static string? WhyNotVolumes(DiskInfo d, ProtectedPaths p)
    {
        const string Unread =
            "Não consegui ler todas as partições deste disco, então não dá para saber se o Windows está usando ele. " +
            "Desconecte, conecte de novo e atualize a lista. " +
            "Se não resolver, desconecte também os outros HDs externos e pendrives. Se ele aparece como \"Offline\" no Gerenciamento de Disco, " +
            "coloque \"Online\" antes.";

        if (!d.VolumesComplete || d.Volumes is null) return Unread;

        var protectedRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in p.Roots)
        {
            if (VolumePath.RootOf(path) is not { } root)
                return "Por segurança, nenhum disco pode ser formatado agora: não consegui confirmar em que disco o Windows e o PS2 Kit estão. " +
                       "Reinicie o computador e tente de novo.";
            protectedRoots.Add(root);
        }
        var userRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in p.UserRoots)
            if (VolumePath.RootOf(path) is { } root) userRoots.Add(root);

        foreach (var volume in d.Volumes)
        {
            IEnumerable<string> paths = volume.Root is null ? volume.AccessPaths : volume.AccessPaths.Prepend(volume.Root);
            foreach (var path in paths)
            {
                if (VolumePath.RootOf(path) is not { } root) return Unread;

                // A mounted folder (D:\Pontos\usb\) makes the disk part of another one, so it is never eligible.
                if (VolumePath.IsFolder(path))
                    return $"Este disco está montado dentro da pasta {path}. No Gerenciamento de Disco, remova esse caminho e atualize a lista.";

                if (protectedRoots.Contains(root))
                    return "Este disco guarda o próprio PS2 Kit ou algo que o Windows está usando. " +
                           "Copie a pasta do PS2 Kit para o PC, abra o programa por lá e tente de novo. " +
                           "Se o aviso continuar, use outro pendrive.";
            }
        }

        // After every volume was checked against the first list, whose words win when both apply.
        foreach (var volume in d.Volumes)
        {
            IEnumerable<string> paths = volume.Root is null ? volume.AccessPaths : volume.AccessPaths.Prepend(volume.Root);
            if (paths.Any(path => VolumePath.RootOf(path) is { } root && userRoots.Contains(root))) return UserData;
        }
        return null;
    }
}
