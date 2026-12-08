using System.Xml.Linq;

namespace PS2Kit.App.Tests;

/// <summary>
/// Every text the user reads comes from Strings.resx (so it can be reviewed and changed in one place). XAML may only
/// point at it ({x:Static}, {Binding}, resources) or hold symbols with no letters ("…", "—", "×", digits).
/// </summary>
public sealed class NoLiteralTextTests
{
    // Attributes that show text to the user (or to a screen reader).
    private static readonly string[] TextAttributes = ["Text", "Content", "Header", "ToolTip", "Title", "AutomationProperties.Name", "AutomationProperties.HelpText", "ToolTipService.ToolTip"];

    // Elements whose literal inner text is shown.
    private static readonly string[] TextElements = ["TextBlock", "Run", "Label", "Button", "CheckBox", "RadioButton", "Hyperlink", "Bold", "Italic", "Span"];

    // Icon art has no text; kept as the only allowed file in case it ever gets a symbol attribute.
    private static readonly string[] AllowedFiles = ["IconDrawing.xaml"];

    private static string AppRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("PS2Kit.sln não encontrado."), "src", "PS2Kit.App");
    }

    private static bool IsAllowed(string value)
    {
        var v = value.Trim();
        if (v.Length == 0) return true;
        if (v.StartsWith('{') && !v.StartsWith("{}")) return true; // markup extension
        return !v.Any(char.IsLetter); // symbols only
    }

    [Fact]
    public void No_literal_user_text_in_xaml()
    {
        var root = AppRoot();
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.xaml", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file);
            if (rel.StartsWith("bin") || rel.StartsWith("obj") || AllowedFiles.Contains(Path.GetFileName(file))) continue;
            var doc = XDocument.Load(file, LoadOptions.SetLineInfo);
            foreach (var el in doc.Descendants())
            {
                foreach (var attr in el.Attributes())
                {
                    var name = attr.Name.LocalName;
                    if (TextAttributes.Contains(name) && !IsAllowed(attr.Value))
                        Report(offenders, rel, el, $"{name}=\"{attr.Value}\"");
                }
                // <Setter Property="ToolTip" Value="literal"/>
                if (el.Name.LocalName == "Setter" && (string?)el.Attribute("Property") is { } prop
                    && TextAttributes.Contains(prop) && el.Attribute("Value") is { } val && !IsAllowed(val.Value))
                    Report(offenders, rel, el, $"Setter {prop}=\"{val.Value}\"");
                if (TextElements.Contains(el.Name.LocalName))
                    foreach (var text in el.Nodes().OfType<XText>().Where(t => !IsAllowed(t.Value)))
                        Report(offenders, rel, el, $"inner text \"{text.Value.Trim()}\"");
            }
        }
        Assert.True(offenders.Count == 0, "Textos literais no XAML (mova para Strings.resx):\n" + string.Join("\n", offenders));
    }

    private static void Report(List<string> list, string rel, XElement el, string what)
    {
        var line = ((System.Xml.IXmlLineInfo)el).LineNumber;
        list.Add($"{rel}:{line}: {what}");
    }
}
