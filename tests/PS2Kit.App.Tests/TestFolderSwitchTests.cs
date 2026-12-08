using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Tests;

/// <summary>
/// "Usar pasta (teste)…" turns any folder of the PC into "the pendrive". The distributed program hides it: it only shows in a
/// development build or with the <c>--pasta-teste</c> option.
/// </summary>
public sealed class TestFolderSwitchTests
{
    [Fact]
    public void Distributed_program_hides_the_test_folder_unless_asked_on_the_command_line()
    {
        Assert.False(App.TestFolderAllowed([], developmentBuild: false));
        Assert.False(App.TestFolderAllowed(["--outra-coisa"], developmentBuild: false));
        Assert.True(App.TestFolderAllowed(["--pasta-teste"], developmentBuild: false));
        Assert.True(App.TestFolderAllowed(["--PASTA-TESTE"], developmentBuild: false));
        Assert.True(App.TestFolderAllowed([], developmentBuild: true));
    }

    [Fact]
    public async Task Hidden_by_default_the_command_is_off_and_the_message_does_not_offer_a_folder()
    {
        var drive = new DriveViewModel(new FakeDriveService(), new FakeDialogs());

        await drive.Refresh.ExecuteAsync(null);

        Assert.False(drive.ShowTestFolder);
        Assert.False(drive.UseFolderCommand.CanExecute(null));
        Assert.Equal(Strings.Drive_NoneFound, drive.Message);
        Assert.DoesNotContain("pasta", drive.Message);
    }

    [Fact]
    public async Task When_allowed_the_command_is_on_and_the_message_offers_the_folder()
    {
        var drive = new DriveViewModel(new FakeDriveService(), new FakeDialogs()) { ShowTestFolder = true };

        await drive.Refresh.ExecuteAsync(null);

        Assert.True(drive.UseFolderCommand.CanExecute(null));
        Assert.Equal(Strings.Drive_NoneFoundOrFolder, drive.Message);
    }

    [Fact]
    public void The_button_of_the_drive_box_follows_the_switch()
    {
        var xaml = File.ReadAllText(Path.Combine(Source(), "Views", "DriveBarView.xaml"));
        var button = xaml[xaml.IndexOf("Strings.Drive_UseFolder}", StringComparison.Ordinal)..];
        button = button[..button.IndexOf("/>", StringComparison.Ordinal)];
        Assert.Contains("Visibility=\"{Binding ShowTestFolder, Converter={StaticResource BoolToVisible}}\"", button);
    }

    [Fact]
    public void Enter_never_applies_the_new_names_on_the_pendrive()
    {
        var xaml = File.ReadAllText(Path.Combine(Source(), "Views", "NameFixesDialog.xaml"));
        var apply = xaml[xaml.IndexOf("Strings.Names_Apply}", StringComparison.Ordinal)..];
        apply = apply[..apply.IndexOf("/>", StringComparison.Ordinal)];
        Assert.DoesNotContain("IsDefault", apply);
        var cancel = xaml[xaml.IndexOf("Strings.Names_Cancel}", StringComparison.Ordinal)..];
        cancel = cancel[..cancel.IndexOf("/>", StringComparison.Ordinal)];
        Assert.Contains("IsDefault=\"True\"", cancel);
        Assert.Contains("IsCancel=\"True\"", cancel);
    }

    private static string Source()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PS2Kit.sln"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "PS2Kit.App");
    }
}
