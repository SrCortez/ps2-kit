using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.Core.Games;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.App.Tests;

/// <summary>The cheat editor window (its ViewModel).</summary>
public sealed class CheatEditorViewModelTests
{
    private static readonly GameCode Code = new("SLUS_215.03");
    private const string Sample = "Mastercode\n901F0A18 0C0516F9\nVida infinita\n201F9A54 000003E7\n2012AB10 00000063\nlinha solta\n";

    private static CheatEditorViewModel Make(CheatParse? current = null, Func<string?>? pick = null,
        Func<string, string?>? read = null, Func<string, bool>? confirm = null) =>
        new("God Hand", Code, current ?? new CheatParse([], 0), pick ?? (() => null), read ?? (_ => null), confirm ?? (_ => false));

    private static Cheat C(string name, params string[] codes) => new(name, codes);

    [Fact]
    public void Opens_the_current_list_with_title_and_raw_warning()
    {
        var vm = Make(new CheatParse([C("Vida", "201F9A54 000003E7", "2012AB10 00000063")], 0));

        Assert.Equal("Cheats: God Hand (SLUS_215.03)", vm.WindowTitle);
        Assert.Equal("Só códigos sem criptografia (RAW). Códigos de CodeBreaker ou Action Replay precisam ser convertidos antes.", vm.RawWarning);
        var item = Assert.Single(vm.Items);
        Assert.Equal("Vida", item.Name);
        Assert.Equal(["201F9A54 000003E7", "2012AB10 00000063"], vm.Result.Single().Codes);
        Assert.Null(vm.Problem);
        Assert.True(vm.CanSave);
    }

    // An empty editor used to show a blank right half; and "↓" dropped to a line of its own.
    [Fact]
    public void An_empty_list_says_how_to_start_and_a_list_with_nothing_selected_says_to_pick()
    {
        var vm = Make();
        Assert.Equal(Strings.Cheats_EmptyHint, vm.EmptyText);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.AddCommand.Execute(null);
        Assert.NotNull(vm.Selected);
        Assert.Null(vm.EmptyText);
        Assert.Contains(nameof(CheatEditorViewModel.EmptyText), raised);

        vm.Selected = null;
        Assert.Equal(Strings.Cheats_PickHint, vm.EmptyText);
        vm.Selected = vm.Items[0];
        vm.DeleteCommand.Execute(null);
        Assert.Equal(Strings.Cheats_EmptyHint, vm.EmptyText);
    }

    [Fact]
    public void The_window_shows_the_empty_hint_and_keeps_the_four_list_buttons_on_one_line() => Ui.Run(async () =>
    {
        var vm = Make();
        var dialog = new PS2Kit.App.Views.CheatEditorDialog { DataContext = vm };   // never shown: only its content is used
        var content = (System.Windows.FrameworkElement)dialog.Content;
        dialog.Content = null;
        content.DataContext = vm;
        Ui.Host(content, 640 - 16, 460 - 40);   // the smallest size the window allows
        await Ui.Settle();
        await Ui.Settle();

        Assert.True(dialog.EmptyHint.IsVisible);
        Assert.Equal(Strings.Cheats_EmptyHint, dialog.EmptyHint.Text);
        var buttons = dialog.ListButtons.Children.OfType<System.Windows.Controls.Button>().ToList();
        Assert.Equal(4, buttons.Count);
        var boxes = buttons.Select(b => b.TransformToAncestor(dialog.ListButtons)
            .TransformBounds(new System.Windows.Rect(0, 0, b.ActualWidth, b.ActualHeight))).ToList();
        Assert.All(boxes, box => Assert.True(Math.Abs(box.Top + box.Height / 2 - (boxes[0].Top + boxes[0].Height / 2)) < 1, "Os botões não estão na mesma linha."));
        Assert.All(boxes, box => Assert.True(box.Left >= -0.5 && box.Right <= dialog.ListButtons.ActualWidth + 0.5, $"Botão cortado: {box}"));
        // No two overlap.
        var ordered = boxes.OrderBy(b => b.Left).ToList();
        for (var i = 1; i < ordered.Count; i++) Assert.True(ordered[i].Left >= ordered[i - 1].Right - 0.5);

        vm.AddCommand.Execute(null);
        await Ui.Settle();
        Assert.False(dialog.EmptyHint.IsVisible);
    });

    [Fact]
    public void Paste_parses_and_reports_ignored()
    {
        var asked = 0;
        var vm = Make(confirm: _ => { asked++; return true; });

        vm.PasteTextCommand.Execute(Sample);

        Assert.Equal(0, asked); // an empty list is never asked about
        Assert.Equal(["Mastercode", "Vida infinita"], vm.Items.Select(i => i.Name));
        Assert.Equal(["201F9A54 000003E7", "2012AB10 00000063"], vm.Result[1].Codes);
        Assert.Equal("1 linha não virou cheat.", vm.Notice);
        Assert.Same(vm.Items[0], vm.Selected);

        var vm2 = Make();
        vm2.PasteTextCommand.Execute("a\nb\nc\n");
        Assert.Empty(vm2.Items);
        Assert.Equal(Strings.Cheats_NothingFound, vm2.Notice);

        var vm3 = Make();
        vm3.PasteTextCommand.Execute("a\nb\nc\nVida\n201F9A54 000003E7\n");
        Assert.Equal("3 linhas não viraram cheat.", vm3.Notice); // a, b and c are names that never got a code
    }

    [Fact]
    public void Import_replace_and_merge()
    {
        var questions = new List<string>();
        var answer = true;
        string? path = "C:\\x\\god.cht";
        var vm = Make(new CheatParse([C("Antiga", "10B8DAFA 00003F00")], 0), pick: () => path,
            read: p => p == "C:\\x\\god.cht" ? "Nova\n201F9A54 000003E7\n" : null,
            confirm: q => { questions.Add(q); return answer; });

        vm.ImportFileCommand.Execute(null); // Sim: troca
        Assert.Equal(["Nova"], vm.Items.Select(i => i.Name));
        Assert.Equal("Trocar a lista atual pelas cheats novas? Sim troca; Não junta as novas ao fim da lista.", Assert.Single(questions));
        Assert.Null(vm.Notice);

        answer = false;
        vm.ImportFileCommand.Execute(null); // Não: junta ao fim
        Assert.Equal(["Nova", "Nova"], vm.Items.Select(i => i.Name));
        Assert.Equal(2, questions.Count);
        Assert.Same(vm.Items[1], vm.Selected);

        path = null; // the user closed the picker
        vm.ImportFileCommand.Execute(null);
        Assert.Equal(2, vm.Items.Count);
        Assert.Equal(2, questions.Count);
    }

    [Fact]
    public void Import_reports_unreadable_and_big_files()
    {
        // The real reader: its own refusal (in Portuguese) is what reaches the screen.
        var dir = Path.Combine(Path.GetTempPath(), "ps2kit-cht-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var big = Path.Combine(dir, "b.txt");
            File.WriteAllBytes(big, new byte[1024 * 1024 + 1]);
            var vm = Make(pick: () => big, read: CheatEditorViewModel.ReadCheatFile);
            vm.ImportFileCommand.Execute(null);
            Assert.Equal(Strings.Cheats_FileTooBig, vm.Notice);
        }
        finally { Directory.Delete(dir, true); }

        var vm2 = Make(pick: () => "a.cht", read: _ => throw new IOException());
        vm2.ImportFileCommand.Execute(null);
        Assert.Equal(Strings.Cheats_ReadFailed, vm2.Notice);

        var vm3 = Make(pick: () => "a.cht", read: _ => null);
        vm3.ImportFileCommand.Execute(null);
        Assert.Equal(Strings.Cheats_ReadFailed, vm3.Notice);
    }

    [Fact]
    public void ReadCheatFile_strips_bom_and_refuses_files_over_1_MB()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ps2kit-cht-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var small = Path.Combine(dir, "a.cht");
            File.WriteAllBytes(small, [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("Vida\n201F9A54 000003E7\n")]);
            Assert.Equal("Vida\n201F9A54 000003E7\n", CheatEditorViewModel.ReadCheatFile(small));

            var big = Path.Combine(dir, "b.txt");
            File.WriteAllBytes(big, new byte[1024 * 1024 + 1]);
            var e = Assert.Throws<InvalidDataException>(() => CheatEditorViewModel.ReadCheatFile(big));
            Assert.Equal(Strings.Cheats_FileTooBig, e.Message);

            var exact = Path.Combine(dir, "c.txt");
            File.WriteAllBytes(exact, new byte[1024 * 1024]);
            Assert.Equal(1024 * 1024, CheatEditorViewModel.ReadCheatFile(exact).Length);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void More_than_255_code_lines_only_shows_a_note()
    {
        var vm = Make();
        vm.AddCommand.Execute(null);
        vm.Selected!.Name = "Vida";
        vm.Selected.CodesText = string.Join("\r\n", Enumerable.Repeat("10B8DAFA 00003F00", 255));
        Assert.Null(vm.LongNote);
        vm.Selected.CodesText += "\r\n10B8DAFA 00003F00";
        Assert.Null(vm.Problem);
        Assert.True(vm.CanSave);
        Assert.Equal("Este arquivo tem mais de 255 linhas de código. No PS2, use \"Escolher no PS2\" e ligue só parte das cheats.", vm.LongNote);
    }

    [Fact]
    public void Problem_blocks_save()
    {
        var vm = Make();
        Assert.True(vm.CanSave); // an empty list is fine: it deletes the file

        vm.AddCommand.Execute(null);
        Assert.NotNull(vm.Selected);
        Assert.Contains("nome está vazio", vm.Problem);
        Assert.False(vm.CanSave);

        vm.Selected!.Name = "Vida";
        Assert.Contains("não tem nenhum código", vm.Problem);

        vm.Selected.CodesText = "zz";
        Assert.Contains("não é válido", vm.Problem);
        Assert.False(vm.CanSave);

        vm.Selected.CodesText = "201f9a54 000003e7\r\n\r\n 2012AB10000000 63 \r\n";
        Assert.Null(vm.Problem);
        Assert.True(vm.CanSave);
        Assert.Equal(["201F9A54 000003E7", "2012AB10 00000063"], vm.Result.Single().Codes);

        vm.Selected.Name = "10B8DAFA00003F00";
        Assert.Contains("parece um código", vm.Problem);
        Assert.False(vm.CanSave);
    }

    [Fact]
    public void Move_and_delete()
    {
        var vm = Make(new CheatParse([C("A", "10B8DAFA 00003F00"), C("B", "10B8DAFA 00003F01"), C("C", "10B8DAFA 00003F02")], 0));

        vm.Selected = vm.Items[0];
        Assert.False(vm.MoveUpCommand.CanExecute(null));
        Assert.True(vm.MoveDownCommand.CanExecute(null));

        vm.MoveDownCommand.Execute(null);
        Assert.Equal(["B", "A", "C"], vm.Items.Select(i => i.Name));
        Assert.Equal("A", vm.Selected!.Name);

        vm.MoveDownCommand.Execute(null);
        Assert.Equal(["B", "C", "A"], vm.Items.Select(i => i.Name));
        Assert.False(vm.MoveDownCommand.CanExecute(null));
        vm.MoveUpCommand.Execute(null);
        Assert.Equal(["B", "A", "C"], vm.Items.Select(i => i.Name));

        vm.Selected = vm.Items[1]; // A
        vm.DeleteCommand.Execute(null);
        Assert.Equal(["B", "C"], vm.Items.Select(i => i.Name));
        Assert.Equal("C", vm.Selected!.Name); // the one that took its place

        vm.DeleteCommand.Execute(null);
        Assert.Equal("B", vm.Selected!.Name); // it was the last: the one before
        vm.DeleteCommand.Execute(null);
        Assert.Empty(vm.Items);
        Assert.Null(vm.Selected);
        Assert.False(vm.DeleteCommand.CanExecute(null));
    }

    [Fact]
    public void The_window_loads_with_the_program_styles() => Ui.Run(async () =>
    {
        var vm = Make(new CheatParse([C("Vida", "201F9A54 000003E7")], 0));
        // Built, not shown: loading the XAML is what resolves every style and resource it names.
        var dialog = new PS2Kit.App.Views.CheatEditorDialog { DataContext = vm };
        await Ui.Settle();

        var buttons = Logical<System.Windows.Controls.Button>(dialog).ToList();
        foreach (var name in new[] { "Salvar", "Cancelar", "+ Nova", "Apagar", "Colar texto…", "Importar arquivo…", "Usar este texto" })
            Assert.Contains(buttons, b => Equals(b.Content, name));
        Assert.Single(buttons, b => b.IsCancel);
    });

    private static IEnumerable<T> Logical<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is T hit) yield return hit;
            if (child is System.Windows.DependencyObject d)
                foreach (var deep in Logical<T>(d)) yield return deep;
        }
    }

    [Fact]
    public void Add_selects_the_new_cheat_at_the_end()
    {
        var vm = Make(new CheatParse([C("A", "10B8DAFA 00003F00")], 0));
        vm.AddCommand.Execute(null);
        Assert.Equal(2, vm.Items.Count);
        Assert.Same(vm.Items[1], vm.Selected);
        Assert.Equal(Strings.Cheats_NoName, vm.Items[1].Display);
    }
}
