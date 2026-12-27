namespace PS2Kit.App;

/// <summary>
/// Functions that are built but stay hidden in the Release build until they pass the test on a real PS2 (decision of the
/// maintainer, 17/12/2026: build everything in sequence, test on the console at the end). On in the Debug build, off in the
/// Release one; a screen takes an instance, so tests can turn each one on or off. A hidden function has no button, command,
/// shortcut or drag that reaches it. Stages 11 and 12 have their own switch here.
/// </summary>
/// <param name="MemoryCardWrites">Everything that writes a memory card on the stick: import a save, go back to the previous
/// card, bring a card from PCSX2 (stage 7, steps 2 and 3). Listing, exporting a <c>.psu</c> and saving a card for PCSX2 on the
/// computer stay visible.</param>
/// <param name="InternalHdd">The goal "HD interno do PS2 (exFAT)" of the Formatar screen (stage 11), hidden until the test with a
/// real hard disk and a PS2 with one. Off: the goal is not on the screen and the formatting client refuses it before Windows
/// asks anything.</param>
/// <param name="NetworkLibrary">The network library (stage 12): a folder of the PC that OPL reads over the network, with its card
/// in the settings and its item in the drive box. Off: nothing on the screen reaches it, and a library saved while it was on
/// is ignored, not written and not lost. Its disk stays protected from formatting either way (see UserDataFolders).</param>
/// <param name="SuperNintendo">Super Nintendo games as items of OPL's Apps list (stage 14). On in the Release build since 27/12/2026 (decision of the maintainer; the list and the covers were seen on a PS2,
/// whether each game opens was not, and the section says so). Off: no
/// section, button, command or shortcut reaches it, the emulator is not in the Apps catalog nor in the credits, and the stick's
/// Super Nintendo games show as plain apps, as before.</param>
/// <param name="Ps1Fixes">Ready fixes for PS1 games from a pack the person downloaded (stage 16), hidden until the test on a PS2.
/// Off: no button, command or shortcut reaches the window, and a pack folder saved while it was on is kept, not used.</param>
/// <param name="English">The program in English (stage 13). On in the Release build since 22/12/2026 (decision of the maintainer; the
/// texts were written by AI and still have no review by a person). Off: always
/// Portuguese, no button to switch, and a saved choice is ignored, not lost; <c>--lang=en</c> still opens it in English, for the review.</param>
public sealed record PendingFeatures(bool MemoryCardWrites, bool InternalHdd = false, bool NetworkLibrary = false, bool English = false,
    bool SuperNintendo = false, bool Ps1Fixes = false)
{
#if DEBUG
    public static PendingFeatures Current { get; } = new(MemoryCardWrites: true, InternalHdd: true, NetworkLibrary: true, English: true, SuperNintendo: true, Ps1Fixes: true);
#else
    public static PendingFeatures Current { get; } = new(MemoryCardWrites: false, InternalHdd: false, NetworkLibrary: false, English: true, SuperNintendo: true, Ps1Fixes: false);
#endif

    /// <summary>The option that shows the goal "HD interno do PS2 (exFAT)" in the distributed program, for the test with a real disk.</summary>
    public const string InternalHddSwitch = "--hd-interno";

    /// <summary>The option that shows the network library in the distributed program, for the test with a PS2 on the network cable.</summary>
    public const string NetworkLibrarySwitch = "--biblioteca-de-rede";

    /// <summary>The option that shows the Super Nintendo section in the distributed program, for the test on a PS2.</summary>
    public const string SuperNintendoSwitch = "--super-nintendo";

    /// <summary>The option that shows "Correções prontas…" for PS1 games in the distributed program, for the test on a PS2.</summary>
    public const string Ps1FixesSwitch = "--correcoes-ps1";

    /// <summary>
    /// What this start of the program shows: the build's own, plus <see cref="InternalHdd"/> with <see cref="InternalHddSwitch"/>
    /// , <see cref="NetworkLibrary"/> with <see cref="NetworkLibrarySwitch"/>, <see cref="SuperNintendo"/> with <see cref="SuperNintendoSwitch"/>
    /// and <see cref="Ps1Fixes"/> with <see cref="Ps1FixesSwitch"/>.
    /// </summary>
    /// <param name="build">The build's own; <see cref="Current"/> when null. Given only by tests.</param>
    public static PendingFeatures For(IReadOnlyList<string> args, PendingFeatures? build = null)
    {
        var own = build ?? Current;
        if (Has(args, InternalHddSwitch)) own = own with { InternalHdd = true };
        if (Has(args, NetworkLibrarySwitch)) own = own with { NetworkLibrary = true };
        if (Has(args, SuperNintendoSwitch)) own = own with { SuperNintendo = true };
        if (Has(args, Ps1FixesSwitch)) own = own with { Ps1Fixes = true };
        return own;
    }

    private static bool Has(IReadOnlyList<string> args, string option) =>
        args.Any(a => string.Equals(a, option, StringComparison.OrdinalIgnoreCase));
}
