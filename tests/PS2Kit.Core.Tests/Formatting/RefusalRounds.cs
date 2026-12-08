using PS2Kit.Core.Formatting;

namespace PS2Kit.Core.Tests.Formatting;

/// <summary>
/// Rounds of the repetition tests in VHD. A refusal at the initial lock, with the disk proved untouched, is the safe
/// behavior of the product when another program has the volume: it is counted, shown and the round is tried again.
/// Anything else fails the test. Pure: the disk is behind the delegates.
/// </summary>
internal static class RefusalRounds
{
    /// <summary>The script copies the lines that start like this to the top of its report.</summary>
    public const string Marker = "RECUSAS NA TRAVA INICIAL:";

    public static bool IsRefusalAtLock(Exception e) =>
        e is DiskFormatException { Failure: { Untouched: true } failure, InnerException: VolumeInUseException }
        && failure.Details.StartsWith(nameof(FormatStage.Locking) + ":", StringComparison.Ordinal);

    /// <param name="attempt">One whole formatting, checked.</param>
    /// <param name="remember">Called before each attempt; what it returns tells what is different now (empty = untouched).</param>
    public static void Run(
        int rounds, int maxRefusals, Action<int> attempt, Func<Func<IReadOnlyList<string>>> remember, Action<string> log, Action pause)
    {
        var refusals = 0;
        var programs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            for (var round = 1; round <= rounds;)
            {
                var whatChanged = remember();
                try
                {
                    attempt(round);
                    log($"Rodada {round} de {rounds}: ok");
                    round++;
                }
                catch (DiskFormatException e) when (IsRefusalAtLock(e))
                {
                    refusals++;
                    var names = ((VolumeInUseException)e.InnerException!).Programs;
                    programs.UnionWith(names);
                    log($"Rodada {round} de {rounds}: recusada na trava inicial (recusa {refusals}). Programas: {Join(names)}");
                    if (whatChanged() is { Count: > 0 } changed)
                        throw new InvalidOperationException($"Rodada {round}: a recusa disse que nada foi apagado, mas mudou: {string.Join(", ", changed)}.", e);
                    log("Disco conferido depois da recusa: igual ao de antes.");
                    if (refusals > maxRefusals)
                        throw new InvalidOperationException($"Rodada {round}: mais de {maxRefusals} recusas na trava inicial.", e);
                    pause();
                }
            }
        }
        finally
        {
            log($"{Marker} {refusals} (até {maxRefusals} são aceitas). Programas citados: {Join(programs)}");
        }
    }

    private static string Join(IReadOnlyCollection<string> names) => names.Count == 0 ? "nenhum" : string.Join(", ", names);
}
