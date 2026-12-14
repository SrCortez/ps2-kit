using System.Text;
using PS2Kit.Core.Client;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.GameConfig;

/// <summary>What the stick holds for one game: its settings, its memory cards and how many cheats it has.</summary>
public sealed record GameConfigData(GameSettings Settings, IReadOnlyList<VmcEntry> Vmcs, int CheatCount, bool HadOldKeys, bool Exists);

/// <summary>
/// The only class that reads or writes per-game configuration (<c>CFG</c>), cheats (<c>CHT</c>) and lists the
/// memory cards (<c>VMC</c>) on the stick. Every path is checked with <see cref="StickGameEdits.Inside"/>,
/// every write goes through a <c>.part</c> file, and nothing is written when the stick is gone.
/// </summary>
public sealed class GameConfigStore(VmcStore vmcs)
{
    private const string CfgFolder = "CFG";
    private const string ChtFolder = "CHT";
    private const string ReadFailedText = "Não consegui ler a configuração deste jogo. Clique em Atualizar e tente de novo.";
    private const string WriteFailedText = "Não deu para gravar no pendrive. Confira se ele está conectado e sem proteção contra gravação e tente de novo.";

    internal const string BackupFailedText = "Não consegui guardar a cópia das cheats antigas, então não mudei nada. Confira se o pendrive tem espaço e não está travado para escrita.";

    public GameConfigData Load(string root, GameCode code)
    {
        var cfg = LoadFile(root, code);
        var cheats = LoadCheats(root, code);
        var hadOld = cfg is not null && OldCfgUpgrade.Needs(cfg);
        // Convert in memory so the window shows (and a later save keeps) what the upgrade turns on, e.g. $GSMSkipVideos -> Mode 4.
        if (cfg is not null) OldCfgUpgrade.Apply(cfg);
        var settings = cfg is null ? new GameSettings() : GameSettings.From(cfg);
        return new GameConfigData(settings, vmcs.List(root), cheats.Cheats.Count, hadOld, cfg is not null);
    }

    /// <summary>Re-reads the real file, so keys this program does not show survive; an empty result deletes the file.</summary>
    public void Save(string root, GameCode code, GameSettings settings)
    {
        var path = CfgPath(root, code);
        RequireStick(root);
        try
        {
            var cfg = File.Exists(path) ? OplCfgFile.Parse(File.ReadAllBytes(path)) : new OplCfgFile();
            OldCfgUpgrade.Apply(cfg);
            settings.ApplyTo(cfg);
            if (cfg.IsEmpty) DeleteFile(path);
            else WriteAtomic(path, cfg.ToBytes());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(WriteFailedText);
        }
    }

    public void Remove(string root, GameCode code)
    {
        var path = CfgPath(root, code);
        RequireStick(root);
        try { DeleteFile(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(WriteFailedText);
        }
    }

    public CheatParse LoadCheats(string root, GameCode code)
    {
        var path = ChtPath(root, code);
        try
        {
            if (!File.Exists(path)) return new CheatParse([], 0);
            return CheatFile.Parse(CheatFile.Decode(File.ReadAllBytes(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(ReadFailedText);
        }
    }

    /// <summary>
    /// Writes the cheats (none: deletes the file). What was there before stays in <c>CHT/&lt;code&gt;.cht.bak</c>; when that
    /// copy cannot be written, nothing changes.
    /// </summary>
    public void SaveCheats(string root, GameCode code, string title, IReadOnlyList<Cheat> cheats)
    {
        var path = ChtPath(root, code);
        RequireStick(root);
        var problem = CheatFile.Problem(cheats);
        if (problem is not null) throw new StickEditException(problem);
        try
        {
            var bytes = cheats.Count == 0 ? null : CheatFile.ToBytes(title, code.Value, cheats);
            if (File.Exists(path))
            {
                var old = File.ReadAllBytes(path);
                if (bytes is not null && old.AsSpan().SequenceEqual(bytes)) return;
                KeepCopy(path, old);
            }
            if (bytes is null) DeleteFile(path);
            else WriteAtomic(path, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(WriteFailedText);
        }
    }

    /// <summary>Codes of the <c>CFG</c> files written by an old OPL; unreadable or oddly named files are skipped.</summary>
    public IReadOnlyList<GameCode> FindOld(string root)
    {
        var found = new List<GameCode>();
        var dir = Path.Combine(root, CfgFolder);
        try
        {
            if (!Directory.Exists(dir)) return found;
            foreach (var file in Directory.EnumerateFiles(dir, "*.cfg").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (!GameCode.TryParse(Path.GetFileNameWithoutExtension(file), out var code)) continue;
                try
                {
                    if (OldCfgUpgrade.Needs(OplCfgFile.Parse(File.ReadAllBytes(file)))) found.Add(code);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return found;
    }

    /// <summary>Converts the files of <paramref name="codes"/>; returns how many were changed.</summary>
    public int UpgradeAll(string root, IReadOnlyList<GameCode> codes)
    {
        RequireStick(root);
        int changed = 0;
        foreach (var code in codes)
        {
            var path = CfgPath(root, code);
            try
            {
                if (!File.Exists(path)) continue;
                var cfg = OplCfgFile.Parse(File.ReadAllBytes(path));
                if (!OldCfgUpgrade.Apply(cfg)) continue;
                WriteAtomic(path, cfg.ToBytes());
                changed++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new StickEditException(WriteFailedText);
            }
        }
        return changed;
    }

    private OplCfgFile? LoadFile(string root, GameCode code)
    {
        var path = CfgPath(root, code);
        try { return File.Exists(path) ? OplCfgFile.Parse(File.ReadAllBytes(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(ReadFailedText);
        }
    }

    private static string CfgPath(string root, GameCode code) => PathIn(root, CfgFolder, code.Value + ".cfg");

    private static string ChtPath(string root, GameCode code) => PathIn(root, ChtFolder, code.Value + ".cht");

    private static string PathIn(string root, string folder, string fileName) =>
        StickGameEdits.Inside(root, Path.Combine(root, folder, fileName))
        ?? throw new StickEditException(WriteFailedText);

    private static void RequireStick(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            throw new StickEditException(StickGameEdits.StickMissingText);
    }

    private static void KeepCopy(string path, byte[] old)
    {
        try { WriteAtomic(path + ".bak", old); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StickEditException(BackupFailedText);
        }
    }

    private static void DeleteFile(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = path + ".part";
        try
        {
            File.WriteAllBytes(part, bytes);
            File.Move(part, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
