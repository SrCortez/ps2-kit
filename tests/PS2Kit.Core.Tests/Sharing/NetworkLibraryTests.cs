using PS2Kit.Core.Sharing;

namespace PS2Kit.Core.Tests.Sharing;

/// <summary>Which folder may be the network library, with a fake Windows (no disk is touched).</summary>
public sealed class NetworkLibraryTests
{
    private const string Vol = @"\\?\Volume{11111111-0000-0000-0000-000000000001}\";

    /// <summary>A pretend PC: every folder listed exists on one internal NTFS disk, unless said otherwise.</summary>
    private sealed class FakeFacts : IFolderFacts
    {
        public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            @"D:\PS2Rede", @"D:\Outra", @"D:\Acervo PS2", @"D:\Acervo PS2\Sub", @"D:\Tudo", @"C:\Perfis\ana", @"C:\Perfis\ana\Documents",
            @"C:\Perfis\ana\Documents\PS2Rede", @"C:\Windows", @"C:\Windows\Temp", @"E:\Pasta", @"D:\PS2Rede2",
        };
        public Dictionary<string, List<string>> Contents { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Links { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Real { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, DriveType> Types { get; } = new(StringComparer.OrdinalIgnoreCase) { [@"E:\"] = DriveType.Removable };
        public Dictionary<string, DiskPlace> Places { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string?> Volumes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ReadOnly { get; } = new(StringComparer.OrdinalIgnoreCase);

        public DriveType TypeOf(string root) => Types.TryGetValue(root, out var t) ? t : DriveType.Fixed;
        public string? PhysicalVolumeOf(string folder) => Volumes.TryGetValue(folder, out var v) ? v : Exists(folder) ? Vol : null;
        public string? RealPathOf(string folder) => Real.TryGetValue(folder, out var r) ? r : Folders.TryGetValue(folder.TrimEnd('\\'), out var real) ? real : null;
        public bool IsLink(string path) => Links.Contains(path.TrimEnd('\\'));
        public DiskPlace PlaceOf(string folder) => Places.TryGetValue(folder, out var p) ? p : DiskPlace.Internal;
        public bool Exists(string folder) => Folders.Contains(folder.TrimEnd('\\'));
        public IReadOnlyList<string> Entries(string folder) => Contents.TryGetValue(folder, out var c) ? c : [];
        public bool IsReadOnly(string folder) => ReadOnly.Contains(folder);
        public Dictionary<string, InsideProblem> Inside { get; } = new(StringComparer.OrdinalIgnoreCase);
        public InsideProblem? ProblemInside(string folder) => Inside.TryGetValue(folder, out var p) ? p : null;
    }

    private readonly FakeFacts _facts = new();
    private NetworkLibrary Rule => new(_facts);

    private static readonly NetworkLibraryLimits Limits = new(
        Forbidden: [@"C:\Windows", @"C:\Program Files", @"D:\PS2 Kit"],
        Personal: [@"C:\Perfis\ana", @"C:\Perfis\ana\Documents", @"C:\Perfis\ana\Downloads"],
        UserGames: [@"D:\Acervo PS2", @"D:\Jogos PS1"])
    {
        Cloud = [@"C:\Perfis\ana\OneDrive"],
    };

    [Fact]
    public void Empty_folder_on_an_internal_disk_is_accepted()
    {
        Assert.Null(Rule.WhyNot(@"D:\PS2Rede", Limits));
        var accepted = Rule.Accept(@"d:\ps2rede\", Limits);
        Assert.Equal(@"D:\PS2Rede", accepted.Path);
        Assert.Equal(Vol, accepted.Volume);
    }

    [Fact]
    public void Folder_that_already_has_opl_folders_is_accepted()
    {
        _facts.Contents[@"D:\PS2Rede"] = ["DVD", "CD", "ART", "CFG", "ul.cfg", "games.bin"];
        Assert.Null(Rule.WhyNot(@"D:\PS2Rede", Limits));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"D:")]
    [InlineData(@"D:\")]
    [InlineData(@"\\?\D:\")]
    public void Drive_root_is_refused(string folder) => Assert.Equal(NetworkLibrary.RootText, Rule.WhyNot(folder, Limits));

    [Fact]
    public void Network_path_and_mapped_drive_are_refused()
    {
        Assert.Equal(NetworkLibrary.NetworkText, Rule.WhyNot(@"\\servidor\jogos", Limits));
        Assert.Equal(NetworkLibrary.NetworkText, Rule.WhyNot(@"\\?\UNC\servidor\jogos", Limits));
        _facts.Types[@"Z:\"] = DriveType.Network;
        _facts.Folders.Add(@"Z:\Jogos");
        Assert.Equal(NetworkLibrary.NetworkText, Rule.WhyNot(@"Z:\Jogos", Limits));
    }

    [Fact]
    public void Usb_sd_or_unknown_disk_is_refused()
    {
        Assert.Equal(NetworkLibrary.ExternalText, Rule.WhyNot(@"E:\Pasta", Limits));
        _facts.Places[@"D:\Outra"] = DiskPlace.External;
        Assert.Equal(NetworkLibrary.ExternalText, Rule.WhyNot(@"D:\Outra", Limits));
        _facts.Places[@"D:\Outra"] = DiskPlace.Unknown;
        Assert.Equal(NetworkLibrary.UnknownText, Rule.WhyNot(@"D:\Outra", Limits));
        _facts.Types[@"F:\"] = DriveType.CDRom;
        _facts.Folders.Add(@"F:\X");
        Assert.Equal(NetworkLibrary.UnknownText, Rule.WhyNot(@"F:\X", Limits));
    }

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\Temp")]
    [InlineData(@"D:\PS2 Kit\dados")]
    public void Windows_program_files_and_the_program_are_refused(string folder)
    {
        _facts.Folders.Add(folder);
        Assert.Equal(NetworkLibrary.SystemText, Rule.WhyNot(folder, Limits));
    }

    [Fact]
    public void A_folder_above_the_program_is_refused()
    {
        _facts.Folders.Add(@"D:\Programas");
        var limits = Limits with { Forbidden = [@"D:\Programas\PS2 Kit"] };
        Assert.Equal(NetworkLibrary.SystemText, Rule.WhyNot(@"D:\Programas", limits));
    }

    [Theory]
    [InlineData(@"C:\Perfis\ana", false)]
    [InlineData(@"C:\Perfis\ana\Documents", false)]
    [InlineData(@"C:\Perfis", false)]
    [InlineData(@"C:\Perfis\ana\Documents\PS2Rede", true)]
    public void Personal_folders_are_refused_but_a_new_folder_inside_is_fine(string folder, bool fine)
    {
        _facts.Folders.Add(folder);
        Assert.Equal(fine ? null : NetworkLibrary.PersonalText, Rule.WhyNot(folder, Limits));
    }

    [Theory]
    [InlineData(@"D:\Acervo PS2")]
    [InlineData(@"D:\Acervo PS2\Sub")]
    [InlineData(@"d:\ACERVO PS2\sub\")]
    [InlineData(@"D:\Jogos PS1\Rede")]
    [InlineData(@"D:\Tudo")]
    public void Library_ps1_and_backup_folders_are_refused(string folder)
    {
        _facts.Folders.Add(folder.TrimEnd('\\'));
        var limits = Limits with { UserGames = [.. Limits.UserGames, @"D:\Tudo\Backup do pendrive"] };
        Assert.Equal(NetworkLibrary.GamesText, Rule.WhyNot(folder, limits));
    }

    [Fact]
    public void Onedrive_is_refused()
    {
        _facts.Folders.Add(@"C:\Perfis\ana\OneDrive\PS2Rede");
        Assert.Equal(NetworkLibrary.CloudText, Rule.WhyNot(@"C:\Perfis\ana\OneDrive\PS2Rede", Limits));
    }

    [Fact]
    public void Folder_with_other_things_is_refused()
    {
        _facts.Contents[@"D:\PS2Rede"] = ["DVD", "fotos.jpg"];
        Assert.Equal(NetworkLibrary.OtherThingsText, Rule.WhyNot(@"D:\PS2Rede", Limits));
    }

    [Fact]
    public void Link_at_the_folder_or_above_it_is_refused()
    {
        _facts.Links.Add(@"D:\PS2Rede");
        Assert.Equal(NetworkLibrary.LinkText, Rule.WhyNot(@"D:\PS2Rede", Limits));
        _facts.Links.Clear();
        _facts.Folders.Add(@"D:\Atalho\PS2Rede");
        _facts.Links.Add(@"D:\Atalho");
        Assert.Equal(NetworkLibrary.LinkText, Rule.WhyNot(@"D:\Atalho\PS2Rede", Limits));
    }

    [Fact]
    public void Dvd_folder_that_is_a_link_is_refused()
    {
        _facts.Contents[@"D:\PS2Rede"] = ["DVD", "CD"];
        _facts.Links.Add(@"D:\PS2Rede\DVD");
        Assert.Equal(NetworkLibrary.LinkText, Rule.WhyNot(@"D:\PS2Rede", Limits));
    }

    [Fact]
    public void Unknown_volume_is_refused()
    {
        _facts.Volumes[@"D:\PS2Rede"] = null;
        Assert.Equal(NetworkLibrary.UnknownText, Rule.WhyNot(@"D:\PS2Rede", Limits));
        Assert.Equal(NetworkLibrary.UnknownText, Rule.WhyNot(@"D:\NaoExiste", Limits));
        Assert.Equal(NetworkLibrary.UnknownText, Rule.WhyNot("", Limits));
    }

    [Fact]
    public void Read_only_folder_is_refused()
    {
        _facts.ReadOnly.Add(@"D:\PS2Rede");
        Assert.Equal(NetworkLibrary.ReadOnlyText, Rule.WhyNot(@"D:\PS2Rede", Limits));
    }

    [Fact]
    public void Subst_letter_and_short_name_resolve_to_the_real_place()
    {
        // P: is a SUBST of D:\Acervo PS2: the real place is inside the games folder.
        _facts.Folders.Add(@"P:\Rede");
        _facts.Real[@"P:\Rede"] = @"D:\Acervo PS2\Rede";
        Assert.Equal(NetworkLibrary.GamesText, Rule.WhyNot(@"P:\Rede", Limits));
        // A short 8.3 name of a good folder is kept by its long name.
        _facts.Folders.Add(@"D:\PS2RED~1");
        _facts.Real[@"D:\PS2RED~1"] = @"D:\PS2Rede";
        Assert.Equal(@"D:\PS2Rede", Rule.Accept(@"D:\PS2RED~1", Limits).Path);
    }

    [Fact]
    public void Dots_are_resolved_before_judging()
    {
        Assert.Equal(NetworkLibrary.GamesText, Rule.WhyNot(@"D:\Outra\..\Acervo PS2\Sub", Limits));
    }

    [Fact]
    public void Similar_names_are_not_inside()
    {
        // D:\PS2Rede2 is not inside D:\PS2Rede, and D:\Acervo PS2x is not inside D:\Acervo PS2.
        _facts.Folders.Add(@"D:\Acervo PS2x");
        Assert.Null(Rule.WhyNot(@"D:\Acervo PS2x", Limits));
        var lib = Rule.Accept(@"D:\PS2Rede", Limits);
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"D:\PS2Rede2\DVD\a.iso"));
    }

    [Fact]
    public void Accept_refuses_what_why_not_refuses()
    {
        var e = Assert.Throws<NetworkLibraryException>(() => Rule.Accept(@"D:\Acervo PS2", Limits));
        Assert.Equal(NetworkLibrary.GamesText, e.Message);
    }

    [Fact]
    public void Require_stops_when_the_volume_changed_the_folder_is_gone_or_became_a_link()
    {
        var lib = Rule.Accept(@"D:\PS2Rede", Limits);
        Rule.Require(lib, Limits);

        _facts.Volumes[@"D:\PS2Rede"] = @"\\?\Volume{22222222-0000-0000-0000-000000000002}\";
        Assert.Equal(NetworkLibrary.MovedText, Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, Limits)).Message);
        _facts.Volumes.Clear();

        _facts.Links.Add(@"D:\PS2Rede");
        Assert.Equal(NetworkLibrary.MovedText, Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, Limits)).Message);
        _facts.Links.Clear();

        _facts.Real[@"D:\PS2Rede"] = @"D:\Outra";
        Assert.Equal(NetworkLibrary.MovedText, Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, Limits)).Message);
        _facts.Real.Clear();

        _facts.Folders.Remove(@"D:\PS2Rede");
        var gone = Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, Limits));
        Assert.Equal(string.Format(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), NetworkLibrary.MissingText, @"D:\PS2Rede"), gone.Message);
    }

    [Fact]
    public void Require_stops_when_a_games_folder_was_moved_around_it_later()
    {
        var lib = Rule.Accept(@"D:\PS2Rede", Limits);
        var later = Limits with { UserGames = [@"D:\"] };
        Assert.Equal(NetworkLibrary.GamesText, Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, later)).Message);
        var inside = Limits with { UserGames = [@"D:\PS2Rede\DVD"] };
        Assert.Equal(NetworkLibrary.GamesText, Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, inside)).Message);
    }

    [Fact]
    public void Require_does_not_ask_for_an_empty_folder_again()
    {
        var lib = Rule.Accept(@"D:\PS2Rede", Limits);
        _facts.Contents[@"D:\PS2Rede"] = ["DVD", "qualquer.txt"];
        Rule.Require(lib, Limits);
    }

    [Fact]
    public void Require_inside_refuses_dots_other_roots_and_a_link_on_the_way()
    {
        var lib = Rule.Accept(@"D:\PS2Rede", Limits);
        Assert.Equal(@"D:\PS2Rede\DVD\a.iso", Rule.RequireInside(lib, @"d:\ps2rede\DVD\a.iso"), ignoreCase: true);
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"D:\PS2Rede\..\Acervo PS2\a.iso"));
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"D:\PS2Rede"));
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"C:\PS2Rede\DVD\a.iso"));
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"\\?\D:\PS2Rede\DVD\a.iso"));
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"D:\PS2Rede\DVD\a.iso:fluxo"));
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, ""));
        _facts.Folders.Add(@"D:\PS2Rede\DVD");
        _facts.Links.Add(@"D:\PS2Rede\DVD");
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"D:\PS2Rede\DVD\a.iso"));
        _facts.Links.Clear();
        _facts.Links.Add(@"D:\PS2Rede\DVD\a.iso");
        Assert.Throws<NetworkLibraryException>(() => Rule.RequireInside(lib, @"D:\PS2Rede\DVD\a.iso"));
    }

    [Fact]
    public void Limits_of_this_pc_hold_windows_the_profile_the_program_and_the_games()
    {
        var limits = NetworkLibraryLimits.ForThisPc([@"X:\Jogos", null, " "]);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.Windows), limits.Forbidden);
        Assert.Contains(AppContext.BaseDirectory, limits.Forbidden);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), limits.Personal);
        Assert.Equal([@"X:\Jogos"], limits.UserGames);
    }

    [Fact]
    public void Every_refusal_is_the_exact_text_of_the_design()
    {
        Assert.Equal("Escolha uma pasta, e não o disco inteiro. Crie uma pasta nova, por exemplo PS2Rede, e escolha ela.", NetworkLibrary.RootText);
        Assert.Equal("Esta pasta fica em outro computador. Escolha uma pasta deste PC.", NetworkLibrary.NetworkText);
        Assert.Equal("Esta pasta fica num pendrive ou HD externo. Para ele, use a caixa Pendrive da tela Jogos. Aqui, escolha uma pasta do PC.", NetworkLibrary.ExternalText);
        Assert.Equal("Esta pasta é do Windows ou de um programa. Crie uma pasta nova só para os jogos da rede.", NetworkLibrary.SystemText);
        Assert.Equal("Esta pasta tem as suas coisas, e a rede toda poderia ler. Crie uma pasta nova só para os jogos da rede.", NetworkLibrary.PersonalText);
        Assert.Equal("Esta pasta é, ou contém, a sua pasta de jogos. Escolha outra: assim o que for mudado na rede nunca mexe nos seus originais.", NetworkLibrary.GamesText);
        Assert.Equal("Esta pasta já tem outros arquivos. Escolha uma pasta vazia, ou uma que já tenha as pastas do OPL (DVD, CD, ART).", NetworkLibrary.OtherThingsText);
        Assert.Equal("Esta pasta é um atalho para outro lugar. Escolha a pasta verdadeira.", NetworkLibrary.LinkText);
        Assert.Equal("Não consegui confirmar onde esta pasta fica. Escolha uma pasta num disco deste PC.", NetworkLibrary.UnknownText);
        Assert.Equal("O Windows não deixa gravar nesta pasta. Escolha outra.", NetworkLibrary.ReadOnlyText);
        Assert.Equal("Não achei a biblioteca de rede em {0}. Se a pasta mudou de lugar, escolha de novo nas Configurações.", NetworkLibrary.MissingText);
        Assert.Equal("A biblioteca de rede mudou de lugar. Por segurança, nada foi feito. Escolha a pasta de novo nas Configurações.", NetworkLibrary.MovedText);
    }

    [Fact]
    public void A_link_or_an_unreadable_folder_anywhere_inside_stops_require_and_the_choice()
    {
        var lib = Rule.Accept(@"D:\PS2Rede", Limits);
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

        _facts.Inside[@"D:\PS2Rede"] = new InsideProblem(@"D:\PS2Rede\DVD\sub\atalho", false);
        var link = string.Format(pt, NetworkLibrary.LinkInsideText, @"D:\PS2Rede\DVD\sub\atalho");
        Assert.Equal(link, Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, Limits)).Message);
        Assert.Equal(link, Rule.WhyNot(@"D:\PS2Rede", Limits));
        Rule.RequirePlace(lib, Limits);   // the check of each single act does not walk

        _facts.Inside[@"D:\PS2Rede"] = new InsideProblem(@"D:\PS2Rede\CFG", true);
        var unreadable = string.Format(pt, NetworkLibrary.UnreadableInsideText, @"D:\PS2Rede\CFG");
        Assert.Equal(unreadable, Assert.Throws<NetworkLibraryException>(() => Rule.Require(lib, Limits)).Message);
        Assert.Contains("nada foi feito", unreadable);

        _facts.Inside.Clear();
        Rule.Require(lib, Limits);
    }

    [Fact]
    public void Same_place_and_nesting_compare_by_text_and_by_real_place()
    {
        _facts.Folders.Add(@"X:");   // the fake keeps folders without the last backslash
        _facts.Real[@"X:\"] = @"D:\PS2Rede";
        _facts.Folders.Add(@"X:\DVD");
        _facts.Real[@"X:\DVD"] = @"D:\PS2Rede\DVD";
        Assert.True(Rule.SamePlace(@"X:\", @"D:\PS2Rede"));
        Assert.True(Rule.SamePlace(@"d:\ps2rede\", @"D:\PS2Rede"));
        Assert.False(Rule.SamePlace(@"D:\Outra", @"D:\PS2Rede"));
        Assert.True(Rule.Nests(@"X:\DVD", @"D:\PS2Rede"));
        Assert.True(Rule.Nests(@"D:\", @"D:\PS2Rede"));
        Assert.False(Rule.Nests(@"D:\PS2Rede2", @"D:\PS2Rede"));
        Assert.False(Rule.Nests("", @"D:\PS2Rede"));
    }
}
