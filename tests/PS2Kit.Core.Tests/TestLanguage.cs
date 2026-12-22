using System.Globalization;
using System.Runtime.CompilerServices;

namespace PS2Kit.Core.Tests;

internal static class TestLanguage
{
    /// <summary>The tests read the Portuguese texts whatever the language of the machine that runs them (GitHub runs an English Windows).</summary>
    [ModuleInitializer]
    internal static void Portuguese() => Texts.Culture = CultureInfo.GetCultureInfo("pt-BR");
}
