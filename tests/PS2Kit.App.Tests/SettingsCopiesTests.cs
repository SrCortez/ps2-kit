using PS2Kit.App.Services;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Library;
using PS2Kit.Core.Redump;
using PS2Kit.Core.Settings;

namespace PS2Kit.App.Tests;

/// <summary>"Conferir as cópias" of the library in Configurações. The backend is a fake: no file is read.</summary>
public sealed class SettingsCopiesTests
{
    private const string Folder = @"X:\Acervo";
    private const string Md5Known = "0123456789abcdef0123456789abcdef";
    private const long Dvd = 4L * 1024 * 1024 * 1024;

    private sealed class Shell : IShellService
    {
        public List<string> Pages { get; } = new();
        public void OpenPage(string url) => Pages.Add(url);
        public void OpenFolder(string path) { }
    }

    private readonly FakeClientBackend _backend = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly Shell _shell = new();

    private static RedumpList List() => RedumpList.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"""
        <datafile><header><name>Sony - PlayStation 2</name><version>2026-12-17 04-20-45</version></header>
        <game name="Jogo Inventado (Brasil)"><rom name="a.iso" size="1" md5="{Md5Known}"/></game>
        </datafile>
        """)));

    private SettingsViewModel Vm()
    {
        _backend.Settings = new AppSettings(Folder);
        return new SettingsViewModel(_backend, _dialogs, _shell, offScreen: work => { work(); return Task.CompletedTask; });
    }

    private static LibraryCopySum Sum(string name, string md5, long image = Dvd) =>
        new($@"{Folder}\{name}.iso", image, DateTime.UnixEpoch, md5, image);

    [Fact]
    public async Task Without_a_list_Yes_downloads_it_and_reads()
    {
        _dialogs.Answers.Enqueue(true);
        _backend.Downloaded = List();
        var vm = Vm();

        await vm.CheckCopiesCommand.ExecuteAsync(null);

        Assert.Equal(["ps2"], _backend.RomListDownloads);
        Assert.Contains("libretro", Assert.Single(_dialogs.Questions));
        Assert.Equal([Folder], _backend.CopyChecks);
        Assert.Single(_dialogs.Reports);
        Assert.Empty(_shell.Pages);
    }

    [Fact]
    public async Task A_failed_download_says_what_to_do_and_reads_nothing()
    {
        _dialogs.Answers.Enqueue(true);
        var vm = Vm();

        await vm.CheckCopiesCommand.ExecuteAsync(null);

        Assert.Empty(_backend.CopyChecks);
        Assert.Contains("Confira a internet", vm.OrganizeMessage);
        Assert.Empty(_dialogs.Reports);
    }

    [Fact]
    public async Task Without_a_list_No_asks_for_the_file_keeps_it_and_reads()
    {
        _dialogs.Answers.Enqueue(false);
        _dialogs.Files.Enqueue(@"C:\Downloads\ps2.zip");
        _backend.RedumpImported = List();
        var vm = Vm();

        await vm.CheckCopiesCommand.ExecuteAsync(null);

        Assert.Empty(_backend.RomListDownloads);
        Assert.Equal([@"C:\Downloads\ps2.zip"], _backend.RedumpImports);
        Assert.Equal([Folder], _backend.CopyChecks);
        Assert.Single(_dialogs.Reports);
    }

    [Fact]
    public async Task A_bad_list_file_says_what_to_do_and_reads_nothing()
    {
        _dialogs.Answers.Enqueue(false);
        _dialogs.Files.Enqueue(@"C:\Downloads\outro.dat");
        _backend.RedumpError = new RedumpListException("Esta lista é de outro videogame. Escolha a lista do PlayStation 2.");
        var vm = Vm();

        await vm.CheckCopiesCommand.ExecuteAsync(null);

        Assert.Empty(_backend.CopyChecks);
        Assert.NotNull(vm.OrganizeMessage);
    }

    [Fact]
    public async Task The_ps1_folder_is_checked_with_its_own_list_by_the_data_track()
    {
        _backend.Redump = List();
        _backend.Ps1List = RedumpList.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes($"""
            clrmamepro ( name "Sony - PlayStation" version "2026.11.14" )
            game ( name "Jogo de PS1 (Brasil)" rom ( name "a (Track 1).bin" size 10 crc 00000001 md5 {Md5Known} ) )
            """)), RomListKind.Ps1);
        _backend.Ps1CopySums = [new(@"Y:\PS1\Jogo (Track 1).bin", 10, DateTime.UnixEpoch, Md5Known, 10)];
        _backend.Settings = new AppSettings(Folder) { Ps1Folder = @"Y:\PS1" };
        var vm = new SettingsViewModel(_backend, _dialogs, _shell, offScreen: work => { work(); return Task.CompletedTask; });

        await vm.CheckCopiesCommand.ExecuteAsync(null);

        Assert.Equal([@"Y:\PS1"], _backend.Ps1CopyChecks);
        var (_, lines) = Assert.Single(_dialogs.Reports);
        Assert.Contains("PlayStation 2:", lines);
        Assert.Contains("PlayStation 1:", lines);
        Assert.Equal(2, lines.Count(l => l.StartsWith("1 igual(is)", StringComparison.Ordinal) || l.StartsWith("0 igual(is)", StringComparison.Ordinal)));
        Assert.Empty(_dialogs.Questions);   // both lists were kept: nothing to ask
    }

    [Fact]
    public async Task The_summary_counts_equal_different_and_cd_and_names_the_different()
    {
        _backend.Redump = List();
        _backend.CopySums =
        [
            Sum("Original", Md5Known),
            Sum("Traduzido", "ffffffffffffffffffffffffffffffff"),
            Sum("Jogo de CD", "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee", 600L * 1024 * 1024),
        ];
        var vm = Vm();
        var checkedTimes = 0;
        vm.LibraryCopiesChecked += () => checkedTimes++;

        await vm.CheckCopiesCommand.ExecuteAsync(null);

        var (title, lines) = Assert.Single(_dialogs.Reports);
        Assert.Equal("Conferir as cópias do acervo", title);
        Assert.Contains("3 jogo(s) com a cópia conferida (3 lido(s) agora).", lines);
        Assert.Contains("1 igual(is) a uma cópia conhecida do disco original.", lines);
        Assert.Contains(lines, l => l.StartsWith("1 diferente(s)", StringComparison.Ordinal));
        Assert.Contains("• Traduzido", lines);
        Assert.Contains(lines, l => l.StartsWith("1 jogo(s) de CD", StringComparison.Ordinal));
        Assert.Equal(1, checkedTimes);
        Assert.False(vm.IsCheckingCopies);
    }

    [Fact]
    public async Task While_reading_organizing_waits_and_Cancelar_stops_keeping_what_was_read()
    {
        _backend.Redump = List();
        _backend.CopyGate = new TaskCompletionSource();
        var vm = Vm();

        var run = vm.CheckCopiesCommand.ExecuteAsync(null);
        Assert.True(vm.IsCheckingCopies);
        Assert.False(vm.OrganizeLibraryCommand.CanExecute(null));
        Assert.False(vm.ChooseLibraryCommand.CanExecute(null));
        Assert.False(vm.CheckCopiesCommand.CanExecute(null));

        // The list is read off the screen thread now: the reading of the games starts a moment later.
        for (var i = 0; i < 500 && _backend.CopyChecks.Count == 0; i++) await Task.Delay(10);
        Assert.Single(_backend.CopyChecks);
        vm.CancelCopiesCommand.Execute(null);
        await run;

        Assert.False(vm.IsCheckingCopies);
        Assert.Contains(Assert.Single(_dialogs.Reports).Lines, l => l.StartsWith("Cancelado.", StringComparison.Ordinal));
        Assert.True(vm.OrganizeLibraryCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_game_that_could_not_be_read_is_shown_as_an_error()
    {
        _backend.Redump = List();
        _backend.CopyReport = new LibraryCopyReport([], 0, [new LibraryCopyFailure("Jogo", new IOException("Disco ausente."))], false);
        var vm = Vm();

        await vm.CheckCopiesCommand.ExecuteAsync(null);

        Assert.Single(_dialogs.Errors);
        Assert.Single(_dialogs.Reports);
    }

    [Fact]
    public void Without_a_library_folder_the_button_is_off()
    {
        Assert.False(new SettingsViewModel(_backend, _dialogs, _shell).CheckCopiesCommand.CanExecute(null));
    }
}
