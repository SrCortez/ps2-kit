using System.Windows.Controls;
using PS2Kit.App.Tests.Fakes;
using PS2Kit.App.ViewModels;
using PS2Kit.App.Views;
using PS2Kit.Core.Apps;
using PS2Kit.Core.Copy;

namespace PS2Kit.App.Tests;

/// <summary>The real "Apps" screen with a fake backend, in a message-only window: nothing appears on the desktop.</summary>
public sealed class AppsViewTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ps2kit-appsview-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void The_screen_loads_and_shows_both_lists_and_the_buttons() => Ui.Run(async () =>
    {
        var recipe = new AppRecipe("opl", AppKind.App, "Open PS2 Loader", "Abre os jogos.", "github.com/exemplo", "OPL", "OPNPS2LD.ELF",
            null, "OPNPS2LD.ELF", null, null, null, null, null, ["OPNPS2LD.ELF"], null);
        var backend = new FakeAppsBackend
        {
            Snapshot = new AppsSnapshot(
                [new StickApp("Open PS2 Loader", Path.Combine(Root, "APPS", "OPL"), "OPNPS2LD.ELF", AppState.UpToDate, "opl", "1.2", null, null, null)],
                [new CatalogEntry(recipe, true, "04/12/2026")], null),
        };
        var vm = new AppsViewModel(backend, new FakeDialogs(), () => false);
        await vm.SetDriveAsync(new DriveTarget(Root, TargetFileSystem.ExFat, 1L << 30));
        await vm.OpenedAsync();   // the tab was opened: only then are drives read
        var view = new AppsView { DataContext = vm };
        Ui.Host(view);
        await Ui.Settle();

        var buttons = Ui.All<Button>(view).Select(b => b.Content as string).ToList();
        Assert.Contains("Reinstalar", buttons);
        Assert.Contains("App do computador…", buttons);
        Assert.Contains("Montar Kit do OPL no pendrive…", buttons);
        Assert.Contains("Procurar versões novas", buttons);
        Assert.Single(Ui.All<DataGrid>(view).Single(g => g.Name == "StickGrid").Items.Cast<StickAppRow>());
        Assert.Contains(Ui.All<CheckBox>(view), c => c.IsVisible && Equals(c.Content, "Com o idioma português"));
    });
}
