using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Library;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The preview of "Organizar nomes do acervo": one row per file that gets a new name, each with a box that starts checked,
/// the files that stay as they are, and a warning when a previous "Desfazer" would be replaced. Choosing renames nothing:
/// the caller renames the <see cref="Chosen"/> rows.
/// </summary>
public sealed class LibraryNamesViewModel
{
    /// <param name="replacesOtherUndo">True when the "Desfazer" that would be replaced is of another folder (or cannot be read).</param>
    public LibraryNamesViewModel(LibraryNamePlan plan, bool replacesUndo, bool replacesOtherUndo = false)
    {
        Rows = plan.Renames.Select(r => new LibraryNameRow(r)).ToList();
        SkippedLines = plan.Skipped.Select(s => $"{Path.GetFileName(s.Path)}: {s.Reason}").ToList();
        Warning = replacesUndo ? Strings.Organize_Warning : replacesOtherUndo ? Strings.Organize_WarningOther : null;
    }

    public IReadOnlyList<LibraryNameRow> Rows { get; }

    /// <summary>The files that stay as they are, one line each: <c>nome: motivo</c>.</summary>
    public IReadOnlyList<string> SkippedLines { get; }

    public bool HasSkipped => SkippedLines.Count > 0;

    public string SkippedTitle => Strings.Organize_SkippedTitle;

    /// <summary>Said above the list when organizing again replaces the previous "Desfazer"; null when it does not.</summary>
    public string? Warning { get; }

    /// <summary>The renames whose box is checked, in the order of the list.</summary>
    public IReadOnlyList<LibraryRename> Chosen => Rows.Where(r => r.Checked).Select(r => r.Rename).ToList();
}

/// <summary>One line of the preview.</summary>
public sealed partial class LibraryNameRow(LibraryRename rename) : ObservableObject
{
    public LibraryRename Rename { get; } = rename;
    public string CurrentName { get; } = rename.FromName;
    public string ProposedName { get; } = rename.ToName;
    public string Folder { get; } = rename.Folder;
    public string Reason { get; } = rename.Reason;

    [ObservableProperty] public partial bool Checked { get; set; } = true;
}
