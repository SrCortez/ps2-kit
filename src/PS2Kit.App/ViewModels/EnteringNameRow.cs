using CommunityToolkit.Mvvm.ComponentModel;

namespace PS2Kit.App.ViewModels;

/// <summary>
/// A marked library game whose name is already taken on the stick ("Escolher" screen). It starts with the name the plan
/// suggests (the code at the end); what the technician types is the title the game is written with.
/// </summary>
public sealed partial class EnteringNameRow : ObservableObject
{
    public EnteringNameRow(string path, string code, string title)
    {
        Path = path;
        Code = code;
        Suggested = title;
        Title = title;
    }

    /// <summary>Where the game is in the library (the key of its title in the choices).</summary>
    public string Path { get; }

    public string Code { get; }

    /// <summary>The file in the library, to tell which game the row is.</summary>
    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>The name the plan suggested when the row was made.</summary>
    public string Suggested { get; }

    /// <summary>The technician changed the suggested name: the row then stays while the game is marked.</summary>
    public bool IsEdited => !string.Equals(Title, Suggested, StringComparison.Ordinal);

    [ObservableProperty] public partial string Title { get; set; }
}
