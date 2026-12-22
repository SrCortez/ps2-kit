using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.MemoryCards;

namespace PS2Kit.App.Services;

/// <summary>The memory card work of the "Memory cards do pendrive" window, kept out of the view model so it can be tested.</summary>
public interface IMemoryCardBackend
{
    /// <summary>The cards of <c>VMC</c> (<see cref="VmcStore.List"/>).</summary>
    IReadOnlyList<VmcEntry> Cards(string root);

    /// <summary>Reads and lists a card (off the screen thread).</summary>
    Task<MemoryCardContents> OpenAsync(string root, string card, CancellationToken ct);

    /// <summary>The title base shared by the program.</summary>
    Task<ITitleLookup> TitlesAsync(CancellationToken ct);

    /// <summary>Writes one save as a <c>.psu</c> in the file chosen in "Salvar como".</summary>
    Task ExportAsync(string root, string card, string folder, string destination, CancellationToken ct);

    /// <summary>Reads a save file of the computer, writing nothing (<see cref="MemoryCardStore.Inspect"/>).</summary>
    Task<McIncoming> InspectAsync(string path, CancellationToken ct);

    /// <summary>Puts a save file on the card, the card that was there kept (<see cref="MemoryCardStore.ImportAsync"/>).</summary>
    Task ImportAsync(string root, string card, string fingerprint, string path, bool replace, CancellationToken ct);

    /// <summary>Swaps the card and the kept one (<see cref="MemoryCardStore.RestorePrevious"/>).</summary>
    /// <returns>The name of a new card made from an extra copy; null otherwise.</returns>
    Task<string?> RestorePreviousAsync(string root, string card);

    /// <summary>Cards a stopped write left under another name (<see cref="MemoryCardStore.CardsToRecover"/>).</summary>
    IReadOnlyList<McStuck> CardsToRecover(string root);

    /// <summary>A PCSX2 card file becomes a new card on the stick (<see cref="MemoryCardStore.BringAsync"/>).</summary>
    Task<VmcEntry> BringAsync(string pcsx2Path, string root, string newName, CancellationToken ct);

    /// <summary>The card as a PCSX2 file in the file chosen in "Salvar como" (<see cref="MemoryCardStore.SendAsync"/>).</summary>
    Task SendAsync(string root, string card, string destination, CancellationToken ct);
}
