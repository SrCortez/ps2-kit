using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Client;
using PS2Kit.Core.Drive;
using PS2Kit.Core.Games;
using PS2Kit.Core.Ps1;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// The "Renomear jogo" window: the title typed by the user and the final name it becomes on the drive
/// (<c>CODE.Title.iso</c> or <c>Title.iso</c> by the file system; the ul.cfg name for a game in parts).
/// </summary>
public sealed partial class RenameViewModel(InstalledGame game, IsoNaming naming, string suggested) : ObservableObject
{
    public InstalledGame Game { get; } = game;

    /// <summary>The window for a PS1 game: the title of its <c>title.cfg</c>, checked by <see cref="Ps1Title.Check"/> (no file name rules).</summary>
    public static RenameViewModel ForPs1(InstalledGame game) =>
        new(game, IsoNaming.New, game.Title) { IsPs1Title = true };

    /// <summary>
    /// The window for an "App do computador": the name the app gets on the drive (<see cref="AppNames.Check"/> decides). The game is only
    /// a stand-in (no code, <see cref="GameStorage.IsoDvd"/>, the file as path, size 0).
    /// </summary>
    public static RenameViewModel ForApp(string elfPath) =>
        new(new InstalledGame(null, Path.GetFileNameWithoutExtension(elfPath), GameStorage.IsoDvd, elfPath, 0, []),
            IsoNaming.New, Path.GetFileNameWithoutExtension(elfPath)) { IsAppName = true };

    /// <summary>The name a Super Nintendo game gets in OPL's Apps list (stage 14): same rules as an app's.</summary>
    public static RenameViewModel ForSnes(string title) =>
        new(new InstalledGame(null, title, GameStorage.IsoDvd, title, 0, []), IsoNaming.New, title) { IsAppName = true };

    private bool IsPs1Title { get; init; }

    private bool IsAppName { get; init; }

    /// <summary>The window title: it says "app" when the name is an app's.</summary>
    public string WindowTitle => IsAppName ? Strings.Rename_AppTitle : Strings.Rename_Title;

    private bool IsUl => Game.Storage == GameStorage.Ul;

    /// <summary>The file name today, or the ul.cfg name for a game in parts.</summary>
    public string CurrentName { get; } = game.Storage is GameStorage.Ul or GameStorage.Ps1 ? game.Title : Path.GetFileName(game.Path);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinalName), nameof(FinalText), nameof(LimitWarning), nameof(CanAccept))]
    public partial string Text { get; set; } = suggested;

    private string Title => IsPs1Title || IsAppName ? (Text ?? "").Replace("\r", "").Replace("\n", "").Trim() : GameFileName.SanitizeTitle(Text ?? "");

    /// <summary>The name the game will have; empty while the title is empty (or, for PS1, not accepted).</summary>
    public string FinalName => IsAppName
        ? (AppNames.Check(Title) is null ? Title : "")
        : IsPs1Title
        ? (Ps1Title.Check(Title) is null ? Title : "")
        : Title.Length == 0 ? "" : StickExam.FinalName(Game, Title, naming);

    /// <summary>"Nome atual: …" for a rename; for an app, only the file that was picked (nothing is being renamed).</summary>
    public string CurrentText => string.Format(Format.Culture, IsAppName ? Strings.Rename_AppFile : Strings.Rename_Current, CurrentName);

    /// <summary>The OK button: "Instalar" for an app, "Renomear" otherwise.</summary>
    public string OkText => IsAppName ? Strings.Apps_Install : Strings.Rename_Ok;
    public string FinalText => string.Format(Format.Culture, Strings.Rename_Final, FinalName);

    /// <summary>Says the name will be cut, or null.</summary>
    public string? LimitWarning
    {
        get
        {
            if (IsAppName) return AppNames.Check(Title);
            if (IsPs1Title) return Ps1Title.Check(Title); // the same cleaned title as FinalName, so warning and OK agree
            if (IsUl) return GameFileName.UlAscii(Title).Length > GameFileName.UlNameMax ? Strings.Rename_TooLongUl : null;
            return Encoding.UTF8.GetByteCount(Title) > GameFileName.IsoTitleMaxBytes ? Strings.Rename_TooLongIso : null;
        }
    }

    /// <summary>A title is typed and the name differs from today's (ordinal: only the letter case changing counts).</summary>
    public bool CanAccept => IsAppName ? FinalName.Length > 0 : Title.Length > 0 && FinalName.Length > 0 && !string.Equals(FinalName, CurrentName, StringComparison.Ordinal);
}
