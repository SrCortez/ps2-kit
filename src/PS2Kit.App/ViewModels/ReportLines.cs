using PS2Kit.App.Errors;

namespace PS2Kit.App.ViewModels;

/// <summary>What the report windows share: a long list is cut short with "e mais N jogos".</summary>
internal static class ReportLines
{
    /// <summary>Most lines in a report window before "e mais N jogos".</summary>
    public const int ListMax = 15;

    public static List<string> Capped(IReadOnlyList<string> lines)
    {
        var list = lines.Take(ListMax).ToList();
        if (lines.Count > ListMax) list.Add(string.Format(Format.Culture, Strings.Report_AndMore, lines.Count - ListMax));
        return list;
    }

    /// <summary>
    /// A list of things that failed, as the one error window: <paramref name="what"/> says what happened, <paramref name="safe"/> what was
    /// done anyway (may be empty), and the list is in the details. It is written to the record too.
    /// </summary>
    public static ErrorInfo AsError(string what, string safe, IReadOnlyList<string> failures)
    {
        var info = new ErrorInfo(what, safe, Strings.Report_DoSeeList, string.Join(Environment.NewLine, Capped(failures)));
        ErrorLog.Default.Write(info, null);
        return info;
    }
}
