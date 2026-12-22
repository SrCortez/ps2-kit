using PS2Kit.Core.Art;
using PS2Kit.Core.Copy;
using PS2Kit.Core.Games;

namespace PS2Kit.Core.Client;

/// <summary>
/// The real <see cref="IGameAdder"/>: the Jogos screen's <see cref="AddGamesService"/> with "OPL antigo" off and every
/// art type by the automatic pick (decision 10 of the plan).
/// </summary>
public sealed class AddGamesAdder(AddGamesService service) : IGameAdder
{
    private static readonly ArtType[] AllArt = Enum.GetValues<ArtType>();

    public async Task<IReadOnlyList<PendingGame>> PrepareAsync(IReadOnlyList<string> isoPaths, DriveTarget target,
        IReadOnlyDictionary<string, string>? titles, CancellationToken ct) =>
        await service.PrepareAsync(isoPaths, target, oldOpl: false, ct, titles).ConfigureAwait(false);

    public Task<GameAddResult> AddAsync(PendingGame game, DriveTarget target, IProgress<CopyProgress> progress, CancellationToken ct) =>
        service.AddAsync(game, target, ArtPickMode.Random, AllArt.ToHashSet(), progress, ct);
}
