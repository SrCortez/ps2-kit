namespace PS2Kit.Core.GameConfig;

public enum CheatMergeKind { Adds, AlreadyThere, AlreadyInMaster, TooMany }

/// <param name="ToAdd">What to append at the end of the list, in order; empty unless <see cref="CheatMergeKind.Adds"/>.</param>
/// <param name="KeepsOwnMaster">The list already has a hook code (starts with 9), so the base's Mastercode is not in <paramref name="ToAdd"/>.</param>
/// <param name="HookIn">
/// Name of the cheat holding that hook when it is not called Mastercode: OPL does not turn it on by itself, so the user must.
/// </param>
public sealed record CheatMergePlan(CheatMergeKind Kind, IReadOnlyList<Cheat> ToAdd, bool KeepsOwnMaster, string? HookIn = null);

/// <summary>Joins a widescreen cheat to the user's list without changing, moving or repeating anything that is there.</summary>
public static class CheatMerge
{
    public const string MasterName = "Mastercode";

    /// <summary>Plans only: <paramref name="current"/> is never changed.</summary>
    public static CheatMergePlan Plan(IReadOnlyList<Cheat> current, WideCheat wide)
    {
        var all = KeysOf(current);
        var free = KeysOf(current.Where(c => !CheatFile.IsMaster(c.Name)));
        var ownHook = all.Any(k => k.StartsWith('9'));

        var missing = wide.Cheats.Where(c => !c.Codes.All(k => all.Contains(Key(k)))).ToList();
        if (missing.Count == 0 && wide.Cheats.Any(c => !c.Codes.All(k => free.Contains(Key(k)))))
            return new CheatMergePlan(CheatMergeKind.AlreadyInMaster, [], ownHook);

        var add = new List<Cheat>();
        // Two hooks may fight each other, and the user's one was already in use.
        if (!ownHook && wide.Hooks.Count > 0) add.Add(new Cheat(MasterName, wide.Hooks, wide.HookLines));
        foreach (var c in missing) add.Add(c with { Name = FreeName(c.Name, current.Concat(add)) });

        if (add.Count == 0) return new CheatMergePlan(CheatMergeKind.AlreadyThere, [], ownHook);
        if (current.Count + add.Count > CheatFile.MaxCheats) return new CheatMergePlan(CheatMergeKind.TooMany, [], ownHook);
        return new CheatMergePlan(CheatMergeKind.Adds, add, ownHook, HookIn(current));
    }

    private static string? HookIn(IReadOnlyList<Cheat> current)
    {
        var holders = current.Where(c => c.Codes.Any(k => Key(k).StartsWith('9'))).ToList();
        return holders.Any(c => CheatFile.IsMaster(c.Name)) ? null : holders.FirstOrDefault()?.Name.Trim();
    }

    /// <summary><paramref name="name"/>, or the same with " (2)", " (3)"… when the list already has it.</summary>
    internal static string FreeName(string name, IEnumerable<Cheat> taken)
    {
        var names = taken.Select(c => c.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = name;
        for (var n = 2; names.Contains(free); n++)
        {
            var end = $" ({n})";
            free = name[..Math.Min(name.Length, CheatFile.MaxName - end.Length)] + end;
        }
        return free;
    }

    private static HashSet<string> KeysOf(IEnumerable<Cheat> cheats) => cheats.SelectMany(c => c.Codes).Select(Key).ToHashSet();

    private static string Key(string code) => code.Replace(" ", "").ToUpperInvariant();
}
