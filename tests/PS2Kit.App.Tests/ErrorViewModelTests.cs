using PS2Kit.App.Errors;
using PS2Kit.App.Services;
using PS2Kit.App.ViewModels;

namespace PS2Kit.App.Tests;

public sealed class ErrorViewModelTests
{
    private static readonly ErrorInfo Info = new("O que houve", "A salvo", "Fazer", "Detalhes");

    private sealed class FakeShell : IShellService
    {
        public List<string> Pages { get; } = new();
        public void OpenPage(string url) => Pages.Add(url);
        public List<string> Opened { get; } = [];
        public void OpenFolder(string path) => Opened.Add(path);
    }

    [Fact]
    public void Exposes_the_parts_and_HasSafe()
    {
        var vm = new ErrorViewModel(Info, @"C:\log");
        Assert.Equal(("O que houve", "A salvo", "Fazer", "Detalhes"), (vm.What, vm.Safe, vm.Do, vm.Details));
        Assert.True(vm.HasSafe);
        Assert.False(new ErrorViewModel(Info with { Safe = "" }, @"C:\log").HasSafe);
    }

    [Fact]
    public void CopyText_has_the_four_parts_with_titles()
    {
        var text = new ErrorViewModel(Info, @"C:\log").CopyText;
        Assert.All(["O que houve: O que houve", "O que está a salvo: A salvo", "O que fazer: Fazer", "Detalhes técnicos: Detalhes"], t => Assert.Contains(t, text));
    }

    [Fact]
    public void Copy_sends_the_text_and_says_so()
    {
        string? copied = null;
        var vm = new ErrorViewModel(Info, @"C:\log", new FakeShell(), t => copied = t);
        vm.CopyCommand.Execute(null);
        Assert.Equal(vm.CopyText, copied);
        Assert.Contains("Copiado", vm.CopyStatus);
    }

    [Fact]
    public void Clipboard_in_use_does_not_crash()
    {
        var vm = new ErrorViewModel(Info, @"C:\log", new FakeShell(), _ => throw new System.Runtime.InteropServices.COMException("CLIPBRD_E_CANT_OPEN"));
        vm.CopyCommand.Execute(null);
        Assert.Contains("Ctrl+C", vm.CopyStatus);
    }

    [Fact]
    public void OpenLogFolder_goes_through_the_shell_service()
    {
        var shell = new FakeShell();
        new ErrorViewModel(Info, @"C:\log", shell, _ => { }).OpenLogFolderCommand.Execute(null);
        Assert.Equal([@"C:\log"], shell.Opened);
    }
}
