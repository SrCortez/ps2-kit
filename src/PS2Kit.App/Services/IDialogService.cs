using PS2Kit.App.Errors;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Client;
using PS2Kit.Core.Formatting;

namespace PS2Kit.App.Services;

/// <summary>Windows and file pickers, kept out of the ViewModels so they can be tested.</summary>
public interface IDialogService
{
    IReadOnlyList<string> PickIsoFiles();
    string? PickFolder(string title);

    /// <summary>Asks which CD/DVD reader to read the game from; the chosen one, or null when cancelled.</summary>
    PS2Kit.Core.Games.OpticalDrive? PickOpticalDrive(IReadOnlyList<PS2Kit.Core.Games.OpticalDrive> drives);
    string? PickImage();

    /// <summary>The "open file" window for one file; the chosen path, or null when cancelled. <paramref name="filter"/> is the Windows form (<c>"Programa do PS2 (ELF)|*.elf"</c>).</summary>
    string? PickFile(string title, string filter);

    /// <summary>The "save as" window; the chosen path, or null when cancelled. <paramref name="filter"/> is the Windows form (<c>"Planilha CSV|*.csv"</c>).</summary>
    string? PickSaveFile(string title, string suggestedName, string filter);
    void ShowArtPicker(ArtPickerViewModel picker);

    /// <summary>Yes/No question; true when the user answers Yes.</summary>
    bool Confirm(string message);

    /// <summary>Warning question for something that cannot be undone: <paramref name="confirmText"/> and "Cancelar"; Cancelar is the default and the Esc button.</summary>
    bool ConfirmDanger(string message, string confirmText);

    /// <summary>The four parts of a formatting error, word for word.</summary>
    void ShowFailure(DiskFailure failure);

    /// <summary>The one error window: the four parts, "Detalhes" closed, copy and the record folder.</summary>
    void ShowError(ErrorInfo info);

    /// <summary>The list of old backups with boxes to choose; the chosen ones, or null for "Agora não".</summary>
    IReadOnlyList<BackupEntry>? PickBackupsToDelete(BackupCleanupViewModel vm);

    /// <summary>The rename window; true when the user accepts (the name is then <see cref="RenameViewModel.FinalName"/>).</summary>
    bool AskRename(RenameViewModel vm);

    /// <summary>The name-fix preview with a box per row; true when the user accepts (the rows kept checked are <see cref="NameFixesViewModel.Chosen"/>).</summary>
    bool PickNameFixes(NameFixesViewModel vm);

    /// <summary>The library-names preview with a box per row; true when the user accepts (the rows kept checked are <see cref="LibraryNamesViewModel.Chosen"/>).</summary>
    bool PickLibraryNames(LibraryNamesViewModel vm);

    /// <summary>The "Converter ZSO para ISO" window with a box per .zso; true when the user accepts (the rows kept checked are <see cref="LibraryZsoViewModel.Chosen"/>).</summary>
    bool PickLibraryZsos(LibraryZsoViewModel vm);

    /// <summary>The "Converter vários jogos" window with a box per game of the stick; true when the user accepts (<see cref="ConvertManyViewModel.Chosen"/>).</summary>
    bool PickConversions(ConvertManyViewModel vm);

    /// <summary>The "Conferir cópia" window: modal, returns when the user closes it (closing it while it runs cancels the calculation).</summary>
    void ShowHash(HashViewModel vm);

    /// <summary>The leftovers window with a box per row; true when the user accepts (the rows kept checked are <see cref="LeftoversViewModel.Chosen"/>).</summary>
    bool PickLeftovers(LeftoversViewModel vm);

    /// <summary>The "Verificar pendrive" window: modal, returns when the user closes it.</summary>
    void ShowDriveCheck(DriveCheckViewModel vm);

    /// <summary>The "Memory cards do pendrive" window: modal, returns when the user closes it (never while a card is written).</summary>
    void ShowMemoryCards(MemoryCardsViewModel vm);

    /// <summary>The window "Consertar a lista de jogos em partes": true for "Gravar a lista".</summary>
    bool PickUlRepair(UlRepairViewModel vm);

    /// <summary>The "Configurar jogo" window: modal; true when the user chose Salvar (or Remover configuração, see <see cref="GameConfigViewModel.RemoveRequested"/>).</summary>
    bool ShowGameConfig(GameConfigViewModel vm);

    /// <summary>The "Configurar jogo de PS1" window: modal; true when the user chose Salvar (the settings are then <see cref="Ps1ConfigViewModel.Result"/>).</summary>
    bool ShowPs1Config(Ps1ConfigViewModel vm);

    /// <summary>The "Correções prontas" window of a PS1 game: modal, returns when the user closes it (never while the stick is written).</summary>
    void ShowPs1Fixes(Ps1FixesViewModel vm);

    /// <summary>The cheat editor window: modal; true when the user chose Salvar (the list is then <see cref="CheatEditorViewModel.Result"/>).</summary>
    bool ShowCheatEditor(CheatEditorViewModel vm);

    /// <summary>A plain window with a list of lines and an OK button.</summary>
    void ShowReport(string title, IReadOnlyList<string> lines);

    /// <summary>Shows the folder in the Windows Explorer.</summary>
    void OpenFolder(string path);

    /// <summary>The licenses window: read-only text with Copiar and Fechar; returns when it is closed.</summary>
    void ShowLicenses(string text);

    /// <summary>The credits window: what is downloaded when needed and what travels inside the program; returns when it is closed.</summary>
    void ShowCredits(IReadOnlyList<CreditRow> downloaded, IReadOnlyList<CreditRow> bundled);
}
