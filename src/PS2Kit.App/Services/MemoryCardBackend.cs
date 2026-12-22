using PS2Kit.Core.GameConfig;
using PS2Kit.Core.Games;
using PS2Kit.Core.MemoryCards;
using PS2Kit.Core.Sharing;

namespace PS2Kit.App.Services;

/// <summary>The real memory card work: <see cref="VmcStore"/> lists, <see cref="MemoryCardStore"/> reads and writes, off the screen thread.</summary>
/// <param name="rules">The network library (stage 12): the inside of a memory card is closed there, here too and not only on the screen.</param>
public sealed class MemoryCardBackend(VmcStore cards, MemoryCardStore store, SharedTitles titles, WriteRules? rules = null) : IMemoryCardBackend
{
    private string Allowed(string root) =>
        rules?.WhyNot(root, TargetAction.MemoryCards) is { } why ? throw new NetworkLibraryException(why) : root;

    public IReadOnlyList<VmcEntry> Cards(string root) => cards.List(root);

    public Task<MemoryCardContents> OpenAsync(string root, string card, CancellationToken ct) =>
        Task.Run(() => store.Open(Allowed(root), card), ct);

    public async Task<ITitleLookup> TitlesAsync(CancellationToken ct) => await titles.GetAsync(ct);

    public Task ExportAsync(string root, string card, string folder, string destination, CancellationToken ct) =>
        Task.Run(() => store.ExportAsync(Allowed(root), card, folder, destination, ct), ct);

    public Task<McIncoming> InspectAsync(string path, CancellationToken ct) => Task.Run(() => store.Inspect(path), ct);

    public Task ImportAsync(string root, string card, string fingerprint, string path, bool replace, CancellationToken ct) =>
        Task.Run(() => store.ImportAsync(Allowed(root), card, fingerprint, path, replace, ct), ct);

    public Task<string?> RestorePreviousAsync(string root, string card) => Task.Run(() => store.RestorePrevious(Allowed(root), card));

    public IReadOnlyList<McStuck> CardsToRecover(string root) => store.CardsToRecover(root);

    public Task<VmcEntry> BringAsync(string pcsx2Path, string root, string newName, CancellationToken ct) =>
        Task.Run(() => store.BringAsync(pcsx2Path, Allowed(root), newName, ct), ct);

    public Task SendAsync(string root, string card, string destination, CancellationToken ct) =>
        Task.Run(() => store.SendAsync(Allowed(root), card, destination, ct), ct);
}
