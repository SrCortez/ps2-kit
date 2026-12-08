namespace PS2Kit.Core.Games;

/// <summary>Finds a game title by disc code (the title database, or a fake in tests).</summary>
public interface ITitleLookup
{
    string? Find(GameCode code);
}
