namespace PS2Kit.Core.GameConfig;

/// <summary>For GSM and cheats: use the general setting, force on, or force off for this game.</summary>
public enum Choice3 { FollowGeneral, On, Off }

/// <summary>The settings of one game that live in its OPL <c>.cfg</c> file.</summary>
public sealed record GameSettings
{
    /// <summary>Compatibility modes, bits 0x01..0x20 (OPL "Mode 1".."Mode 6").</summary>
    public int CompatModes { get; init; }
    public string? Vmc1 { get; init; }
    public string? Vmc2 { get; init; }
    public Choice3 Gsm { get; init; }
    /// <summary>Index into <see cref="GsmModeNames"/>, 0..28.</summary>
    public int GsmMode { get; init; }
    public int GsmX { get; init; }
    public int GsmY { get; init; }
    public bool GsmFieldFix { get; init; }
    public Choice3 Cheats { get; init; }
    /// <summary>True = the player picks the cheats on screen (<c>$CheatMode=1</c>).</summary>
    public bool CheatsChoose { get; init; }
    public string? Genre { get; init; }
    public string? Release { get; init; }
    public string? Developer { get; init; }
    public string? Description { get; init; }

    private const int ModeMask = 0x3F;

    private static readonly string[] GsmKeys =
        ["$GSMSource", "$EnableGSM", "$GSMVMode", "$GSMXOffset", "$GSMYOffset", "$GSMFIELDFix"];

    private static readonly string[] CheatKeys = ["$CheatsSource", "$EnableCheat", "$CheatMode"];

    /// <summary>Keys that, when present, make the file "customized" (<c>$ConfigSource=1</c>), including ones this program does not edit.</summary>
    private static readonly string[] SettingKeys =
    [
        "$Compatibility", "$VMC_0", "$VMC_1", "$GSMSource", "$CheatsSource", "$DMA", "$AltStartup", "$DNAS",
        "$PADEMUSource", "$PadMacroSource", "$CustomLanguageSource"
    ];

    /// <summary>The 29 GSM video modes, in the order OPL uses (the index is stored in <c>$GSMVMode</c>).</summary>
    public static readonly IReadOnlyList<string> GsmModeNames =
    [
        "NTSC", "NTSC Non Interlaced", "PAL", "PAL Non Interlaced", "PAL @60Hz", "PAL @60Hz Non Interlaced",
        "PS1 NTSC (HDTV 480p @60Hz)", "PS1 PAL (HDTV 576p @50Hz)", "HDTV 480p @60Hz", "HDTV 576p @50Hz",
        "HDTV 720p @60Hz", "HDTV 1080i @60Hz", "HDTV 1080i @60Hz Non Interlaced",
        "VGA 640x480p @60Hz", "VGA 640x480p @72Hz", "VGA 640x480p @75Hz", "VGA 640x480p @85Hz",
        "VGA 640x960i @60Hz",
        "VGA 800x600p @56Hz", "VGA 800x600p @60Hz", "VGA 800x600p @72Hz", "VGA 800x600p @75Hz", "VGA 800x600p @85Hz",
        "VGA 1024x768p @60Hz", "VGA 1024x768p @70Hz", "VGA 1024x768p @75Hz", "VGA 1024x768p @85Hz",
        "VGA 1280x1024p @60Hz", "VGA 1280x1024p @75Hz"
    ];

    /// <summary>The six compatibility modes: bit, name and a short hint in plain Portuguese.</summary>
    public static readonly IReadOnlyList<(int Bit, string Name, string Hint)> Modes =
    [
        (0x01, "Modo 1 – Leitura precisa", "Lê o disco de forma mais cuidadosa; use se o jogo travar ou falhar ao carregar."),
        (0x02, "Modo 2 – Leitura síncrona", "Lê o disco passo a passo, mais devagar e mais seguro; use se o jogo falhar ao carregar partes."),
        (0x04, "Modo 3 – Desligar ganchos do sistema", "Não deixa o jogo mexer nas funções do console; use se ele travar logo ao abrir."),
        (0x08, "Modo 4 – Pular vídeos", "Pula os vídeos do jogo; use se ele travar num vídeo."),
        (0x10, "Modo 5 – Simular DVD de duas camadas", "Faz o jogo achar que o disco tem duas camadas; use se ele travar no meio, mesmo com a imagem inteira."),
        (0x20, "Modo 6 – Desligar a volta ao menu pelo controle (IGR)", "Desliga o atalho do controle que volta ao menu; use se o jogo sair sozinho para o menu.")
    ];

    public static GameSettings From(OplCfgFile f)
    {
        return new GameSettings
        {
            CompatModes = f.GetInt("$Compatibility") & ModeMask,
            Vmc1 = NullIfEmpty(f.Get("$VMC_0")),
            Vmc2 = NullIfEmpty(f.Get("$VMC_1")),
            Gsm = ReadChoice(f, "$GSMSource", "$EnableGSM"),
            GsmMode = Math.Clamp(f.GetInt("$GSMVMode"), 0, GsmModeNames.Count - 1),
            GsmX = Math.Clamp(f.GetInt("$GSMXOffset"), -100, 100),
            GsmY = Math.Clamp(f.GetInt("$GSMYOffset"), -100, 100),
            GsmFieldFix = f.GetInt("$GSMFIELDFix") != 0,
            Cheats = ReadChoice(f, "$CheatsSource", "$EnableCheat"),
            CheatsChoose = f.GetInt("$CheatMode") == 1,
            Genre = NullIfEmpty(f.Get("Genre")),
            Release = NullIfEmpty(f.Get("Release")),
            Developer = NullIfEmpty(f.Get("Developer")),
            Description = NullIfEmpty(f.Get("Description")),
        };
    }

    public void ApplyTo(OplCfgFile f)
    {
        f.SetInt("$Compatibility", CompatModes & ModeMask);
        f.Set("$VMC_0", Vmc1);
        f.Set("$VMC_1", Vmc2);

        foreach (var k in GsmKeys) f.Remove(k);
        if (Gsm != Choice3.FollowGeneral) f.SetInt("$GSMSource", 1);
        if (Gsm == Choice3.On)
        {
            f.SetInt("$EnableGSM", 1);
            f.SetInt("$GSMVMode", Math.Clamp(GsmMode, 0, GsmModeNames.Count - 1));
            f.SetInt("$GSMXOffset", Math.Clamp(GsmX, -100, 100));
            f.SetInt("$GSMYOffset", Math.Clamp(GsmY, -100, 100));
            f.SetInt("$GSMFIELDFix", GsmFieldFix ? 1 : 0);
        }

        foreach (var k in CheatKeys) f.Remove(k);
        if (Cheats != Choice3.FollowGeneral) f.SetInt("$CheatsSource", 1);
        if (Cheats == Choice3.On)
        {
            f.SetInt("$EnableCheat", 1);
            f.SetInt("$CheatMode", CheatsChoose ? 1 : 0);
        }

        f.Set("Genre", OneLine(Genre));
        f.Set("Release", OneLine(Release));
        f.Set("Developer", OneLine(Developer));
        f.Set("Description", OneLine(Description));

        f.SetInt("$ConfigSource", SettingKeys.Any(k => f.Get(k) is not null) ? 1 : 0);
    }

    private static Choice3 ReadChoice(OplCfgFile f, string sourceKey, string enableKey) =>
        f.Get(sourceKey) is null ? Choice3.FollowGeneral
        : f.GetInt(enableKey) != 0 ? Choice3.On
        : Choice3.Off;

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private static string? OneLine(string? s) => s?.Replace('\r', ' ').Replace('\n', ' ');
}
