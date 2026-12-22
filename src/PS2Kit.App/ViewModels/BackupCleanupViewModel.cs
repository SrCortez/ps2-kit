using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Client;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The question shown when the program opens with backups older than 1 day: one line per backup (date, stick, games,
/// size) with a box to choose it. Games and size come from the entries as the backup list returned them (read from each
/// backup's own record). Choosing deletes nothing: the caller asks once more and only then deletes.
/// </summary>
public sealed class BackupCleanupViewModel
{
    public BackupCleanupViewModel(IReadOnlyList<BackupEntry> entries)
    {
        Rows = entries.Select(e => new BackupCleanupRow(e)).ToList();
        HeaderText = string.Format(Format.Culture, Strings.Client_CleanupHeader, Format.Backups(entries.Count), Format.Size(entries.Sum(e => e.SizeBytes)));
    }

    public IReadOnlyList<BackupCleanupRow> Rows { get; }

    /// <summary>"Há 3 backups de pendrives atualizados (12,4 GB). Deseja limpar?"</summary>
    public string HeaderText { get; }

    /// <summary>The backups whose box is checked, in the order of the list.</summary>
    public IReadOnlyList<BackupEntry> Chosen => Rows.Where(r => r.Checked).Select(r => r.Entry).ToList();
}

/// <summary>One backup in the cleanup question; starts unchecked, so nothing is deleted without choosing it.</summary>
public sealed partial class BackupCleanupRow(BackupEntry entry) : ObservableObject
{
    public BackupEntry Entry { get; } = entry;

    /// <summary>"01/12/2026 10:00 · PS2 · 3 jogos · 2,0 GB" (local time).</summary>
    public string Text { get; } = string.Format(Format.Culture, Strings.Client_CleanupRow,
        entry.CreatedUtc.ToLocalTime().ToString(Strings.Format_DateTime, Format.Culture), entry.StickLabel, Format.Games(entry.Games), Format.Size(entry.SizeBytes));

    [ObservableProperty] public partial bool Checked { get; set; }
}
