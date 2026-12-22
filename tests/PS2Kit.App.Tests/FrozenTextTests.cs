using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PS2Kit.App;
using PS2Kit.Core;

namespace PS2Kit.App.Tests;

/// <summary>
/// A text read once into a static field (const, static readonly, static list, static constructor) stays in the language
/// of that moment: the screen would mix languages after the language changes. This looks at every static field of the
/// program and the core, and at what is inside lists, tuples and records kept there.
/// </summary>
public sealed partial class FrozenTextTests
{
    // Type.Field that may keep its text, each with the reason.
    private static readonly string[] Allowed =
    [
        // Written into the cheat file on the stick and compared with what is there; the PS2 shows it as it is.
        "WideCheatFile.DefaultName",
        // The name of the program, the same in every language; the second one is also a mark saved in the backup.
        "ProductInfo.Name",
        "BackupManifest.ProgramMark",
        // The name of the backup folder on the drive the person chose: a folder name on disk is never translated.
        "BackupRegistry.ParentFolder",
        "BackupWriter.ParentFolder",
        // Words of the folder names of a PS1 fix pack ("disco", "version") left out when two names are compared; not a text.
        "Ps1FixNames.VariantWords",
        // Portuguese articles the fix of "pendrive" for the network library swaps in the Portuguese texts; grammar, not a text.
        "LibraryWords.Articles",
    ];

    [Fact]
    public void No_static_field_keeps_a_text_of_the_screen()
    {
        var texts = ScreenTexts();
        var found = new List<string>();
        foreach (var assembly in new[] { typeof(App).Assembly, typeof(Texts).Assembly })
        foreach (var type in Types(assembly))
        {
            if (type.Name is nameof(Texts) or nameof(Strings)) continue;
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (type.ContainsGenericParameters) break;
                object? value;
                try
                {
                    value = field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null);
                }
                catch (Exception e) when (e is TypeInitializationException or TargetInvocationException or InvalidOperationException
                                              or NotSupportedException or FieldAccessException)
                {
                    continue;
                }
                var name = $"{type.Name}.{field.Name}";
                if (Allowed.Contains(name)) continue;
                foreach (var text in StringsIn(value, 0))
                    if (IsScreenText(texts, text)) found.Add($"{type.FullName}.{field.Name}: \"{text}\"");
            }
        }
        Assert.True(found.Count == 0, "Texto de tela guardado em campo estático (leia na hora, com =>):\n" + string.Join("\n", found));
    }

    [Fact]
    public void The_search_sees_a_text_inside_a_list_of_tuples()
    {
        IReadOnlyList<(int, string)> list = [(1, Texts.Language_Code)];
        Assert.Contains(Texts.Language_Code, StringsIn(list, 0));
    }

    private sealed record Inner(string Text);
    private sealed record Outer(int Number, Inner Inside);

    [Fact]
    public void The_search_sees_a_text_inside_a_dictionary()
    {
        var map = new Dictionary<string, string> { ["chave"] = Texts.DiskFormatter_Done };
        Assert.Contains(Texts.DiskFormatter_Done, StringsIn(map, 0));
    }

    [Fact]
    public void The_search_sees_a_text_kept_in_a_lazy()
    {
        var lazy = new Lazy<string>(() => Texts.DiskFormatter_Done);
        Assert.Contains(Texts.DiskFormatter_Done, StringsIn(lazy, 0));
    }

    [Fact]
    public void The_search_sees_a_text_inside_a_record_inside_a_record()
    {
        var outer = new Outer(1, new Inner(Texts.DiskFormatter_Done));
        Assert.Contains(Texts.DiskFormatter_Done, StringsIn(outer, 0));
    }

    [Fact]
    public void A_sentence_already_built_with_its_holes_filled_is_a_text_of_the_screen()
    {
        Assert.True(IsScreenText(ScreenTexts(), TextFormat.With(Texts.DiskFormatter_Check, "tamanho")));
    }

    [Fact]
    public void A_text_of_one_word_without_accent_is_a_text_of_the_screen()
    {
        Assert.True(IsScreenText(ScreenTexts(), Texts.DiskFormatter_Done));
        Assert.True(IsScreenText(ScreenTexts(), Texts.DiskFormatter_Formatting));
    }

    /// <summary>The text itself, or a sentence of the files with its holes ({0}) already filled.</summary>
    private static bool IsScreenText(HashSet<string> texts, string text) =>
        texts.Contains(text) || Templates.Value.Any(t => t.IsMatch(text));

    /// <summary>The sentences with holes, as patterns; only those with enough fixed text to mean something.</summary>
    private static readonly Lazy<List<Regex>> Templates = new(() => ScreenTexts()
        .Where(s => Hole().IsMatch(s) && Hole().Replace(s, "").Count(char.IsLetter) >= 6)
        .Select(s => new Regex("^" + string.Join("(?s:.*?)", Hole().Split(s).Select(Regex.Escape)) + "$"))
        .ToList());

    [GeneratedRegex(@"\{\d+(?:[,:][^}]*)?\}")]
    private static partial Regex Hole();

    /// <summary>Every text of both resource files with four letters or more and a small letter: a sentence or a word of the screen.</summary>
    private static HashSet<string> ScreenTexts()
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var manager in new[] { Strings.ResourceManager, Texts.ResourceManager })
        foreach (DictionaryEntry e in manager.GetResourceSet(CultureInfo.InvariantCulture, true, true)!)
            if (e.Value is string s && s.Count(char.IsLetter) >= 4 && s.Any(char.IsLower))
                set.Add(s);
        return set;
    }

    private static IEnumerable<Type> Types(Assembly a)
    {
        try { return a.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); }
    }

    private static IEnumerable<string> StringsIn(object? value, int depth)
    {
        if (value is null || depth > 4) yield break;
        if (value is string s) { yield return s; yield break; }
        var type = value.GetType();
        if (type.IsPrimitive || type.IsEnum || value is Type or Delegate or Assembly or CultureInfo or ResourceManager) yield break;
        if (value is ITuple tuple)
        {
            for (var i = 0; i < tuple.Length; i++)
                foreach (var x in StringsIn(tuple[i], depth + 1)) yield return x;
            yield break;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Lazy<>))
        {
            // Read once and kept: the first language wins. Reading it here is what the program would do anyway.
            foreach (var x in StringsIn(type.GetProperty(nameof(Lazy<int>.Value))!.GetValue(value), depth + 1)) yield return x;
            yield break;
        }
        if (value is IDictionary map)
        {
            foreach (DictionaryEntry e in map)
            {
                foreach (var x in StringsIn(e.Key, depth + 1)) yield return x;
                foreach (var x in StringsIn(e.Value, depth + 1)) yield return x;
            }
            yield break;
        }
        if (value is IEnumerable list)
        {
            var n = 0;
            foreach (var item in list)
            {
                if (n++ > 500) break;
                foreach (var x in StringsIn(item, depth + 1)) yield return x;
            }
            yield break;
        }
        // Records and plain data of our own, also one inside another: what they keep (a property computed on each read keeps none).
        if (type.Assembly != typeof(App).Assembly && type.Assembly != typeof(Texts).Assembly && type.Assembly != typeof(FrozenTextTests).Assembly) yield break;
        foreach (var f in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        foreach (var x in StringsIn(f.GetValue(value), depth + 1)) yield return x;
    }
}
