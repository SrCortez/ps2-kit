using System.Diagnostics;

namespace PS2Kit.App.Tests.Fakes;

/// <summary>Waits for something that happens on another thread (a progress report posted to the screen thread).</summary>
internal static class Waiting
{
    /// <summary>Polls until <paramref name="condition"/> holds; one deadline of 10 s for the whole wait.</summary>
    public static async Task Until(Func<bool> condition, string what = "the condition")
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException(what + " never became true");
            await Task.Delay(1);
        }
    }
}
