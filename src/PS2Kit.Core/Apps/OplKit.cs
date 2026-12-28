using System.Text;
using PS2Kit.Core.Client;
using PS2Kit.Core.Copy;

namespace PS2Kit.Core.Apps;

/// <summary>
/// The <c>KIT-OPL</c> folder for a PS2 that is already unlocked: <c>BOOT</c> and <c>OPL</c> to copy to the memory card
/// with wLaunchELF, plus a how-to. Built beside the old kit and swapped in at the end, so a failure keeps the old one.
/// </summary>
public static class OplKit
{
    public const string FolderName = "KIT-OPL";

    private static string OutsideText => Texts.OplKit_OutsideText;
    private static string WriteFailText => Texts.OplKit_WriteFailText;

    private const string ReadmeName = "LEIA-ME-ATUALIZAR.txt";
    private const string ConfApps = "uLaunchelf=mc0:/BOOT/BOOT2.ELF\n";

    private static readonly string[] Readme =
    [
        "Como atualizar o OPL do memory card",
        "1. Ligue o PS2 com este pendrive e abra o wLaunchELF.",
        "2. Entre em mass:/KIT-OPL/.",
        "3. Marque as pastas BOOT e OPL e escolha Copiar.",
        "4. Volte, entre em mc0:/ e escolha Colar. Se perguntar, aceite substituir.",
        "5. Desligue e ligue o PS2 de novo.",
        "Atenção: copiar a pasta OPL troca o conf_apps.cfg do memory card (a lista de apps do OPL).",
        "Em console com chip (Matrix e parecidos), o OPL continua abrindo como antes, ao ligar ou segurando R1: o chip abre o BOOT.ELF da pasta BOOT, que agora é o OPL novo.",
        "Para abrir o wLaunchELF depois: no OPL, vá à lista de apps e escolha uLaunchelf. Com FreeMcBoot ou PS2BBL, também dá para segurar R2 ao ligar o PS2 (vale para o atalho que usa BOOT2.ELF; se o atalho for outro, o OPL abre normalmente).",
    ];

    public static bool Exists(string root) => Directory.Exists(Path.Combine(root, FolderName));

    /// <summary>
    /// True when <c>KIT-OPL</c> at <paramref name="root"/> is the kit this program builds: its how-to and
    /// <c>BOOT\BOOT.ELF</c> are there and nothing else sits beside <c>BOOT</c>, <c>OPL</c> and the how-to. A folder of the
    /// person with the same name and other things inside is not the kit.
    /// </summary>
    public static bool IsKit(string root)
    {
        var kit = Path.Combine(root, FolderName);
        try
        {
            if (!File.Exists(Path.Combine(kit, ReadmeName)) || !File.Exists(Path.Combine(kit, "BOOT", "BOOT.ELF"))) return false;
            return Directory.EnumerateFileSystemEntries(kit).Select(Path.GetFileName)
                .All(n => n is not null && (n.Equals("BOOT", StringComparison.OrdinalIgnoreCase) || n.Equals("OPL", StringComparison.OrdinalIgnoreCase)
                    || n.Equals(ReadmeName, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <param name="lang">The language package; null builds the kit without a language file (a program in English: the OPL already starts in English).</param>
    public static async Task WriteAsync(string root, AppPackage opl, AppPackage wlaunchelf, AppPackage? lang, CancellationToken ct, OplLanguage? language = null)
    {
        language ??= OplLanguage.Current;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) throw new StickEditException(StickGameEdits.StickMissingText);
        var kit = StickGameEdits.Inside(root, Path.Combine(root, FolderName))
            ?? throw new StickEditException(OutsideText);

        var oplElf = Need(opl, "OPNPS2LD.ELF", "Open PS2 Loader");
        var wlElf = Need(wlaunchelf, "BOOT.ELF", "wLaunchELF");
        var lng = lang is null ? null : Need(lang, language.LngFile, Texts.OplKit_WriteAsync);
        var font = lang is null ? null : Need(lang, language.FontFile, Texts.OplKit_WriteAsync);

        SweepLeftovers(root);
        var staging = kit + ".novo-" + Guid.NewGuid().ToString("N");
        var old = kit + ".velho-" + Guid.NewGuid().ToString("N");
        var movedOld = false;
        try
        {
            Directory.CreateDirectory(Path.Combine(staging, "BOOT"));
            Directory.CreateDirectory(Path.Combine(staging, "OPL"));
            await CopyAsync(oplElf, Path.Combine(staging, "BOOT", "BOOT.ELF"), ct).ConfigureAwait(false);
            await CopyAsync(wlElf, Path.Combine(staging, "BOOT", "BOOT2.ELF"), ct).ConfigureAwait(false);
            if (lng is not null) await CopyAsync(lng, Path.Combine(staging, "OPL", language.LngFile), ct).ConfigureAwait(false);
            if (font is not null) await CopyAsync(font, Path.Combine(staging, "OPL", language.FontFile), ct).ConfigureAwait(false);
            await WriteAsync(Path.Combine(staging, "OPL", "conf_apps.cfg"), new UTF8Encoding(false).GetBytes(ConfApps), ct).ConfigureAwait(false);
            // The last line names the language that went along, so it follows the language of the program; no file, no line.
            var lines = lang is null ? Readme : Readme.Append(Texts.OplKit_ReadmeLanguage);
            var text = string.Concat(lines.Select(l => l + "\r\n"));
            await WriteAsync(Path.Combine(staging, ReadmeName), [.. Encoding.UTF8.GetPreamble(), .. new UTF8Encoding(false).GetBytes(text)], ct)
                .ConfigureAwait(false);

            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(kit)) { Directory.Move(kit, old); movedOld = true; }
            Directory.Move(staging, kit);
        }
        catch (Exception e)
        {
            // Put the old kit back before anything else, so a failed swap never leaves the stick without one.
            try { if (movedOld && !Directory.Exists(kit)) Directory.Move(old, kit); }
            catch (Exception back) when (back is IOException or UnauthorizedAccessException) { }
            TryDelete(staging);
            if (e is WriteNotKeptException) throw new StickEditException(WriteNotKeptException.Text);
            if (e is IOException or UnauthorizedAccessException)
                throw new StickEditException(Directory.Exists(root) ? WriteFailText : StickGameEdits.StickMissingText);
            throw;
        }
        TryDelete(old);
    }

    /// <summary>Best-effort removal of folders a broken earlier run left at the stick root.</summary>
    private static void SweepLeftovers(string root)
    {
        try
        {
            foreach (var pattern in new[] { FolderName + ".novo-*", FolderName + ".velho-*" })
                foreach (var dir in Directory.GetDirectories(root, pattern))
                    if (StickGameEdits.Inside(root, dir) is not null) TryDelete(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Need(AppPackage package, string name, string title) =>
        package.Files.TryGetValue(name, out var path) && File.Exists(path)
            ? path
            : throw new AppDownloadException(TextFormat.With(Texts.OplKit_Need, title));

    private static async Task CopyAsync(string source, string target, CancellationToken ct)
    {
        var part = target + ".part";
        await using (var src = File.OpenRead(source))
        await using (var dst = File.Create(part))
        {
            await src.CopyToAsync(dst, ct).ConfigureAwait(false);
            dst.Flush(true);
        }
        await WrittenCheck.VerifyCopyAsync(source, part, ct).ConfigureAwait(false);
        File.Move(part, target, overwrite: true);
    }

    private static async Task WriteAsync(string target, byte[] bytes, CancellationToken ct)
    {
        var part = target + ".part";
        await File.WriteAllBytesAsync(part, bytes, ct).ConfigureAwait(false);
        await WrittenCheck.VerifyBytesAsync(part, bytes, ct).ConfigureAwait(false);
        File.Move(part, target, overwrite: true);
    }
}
