using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS2Kit.App.Errors;
using PS2Kit.Core.GameConfig;

namespace PS2Kit.App.ViewModels;

/// <summary>"Procurar cheat de tela larga": looks for it, shows what would come in and adds it to the list only when told to.</summary>
public sealed partial class CheatEditorViewModel
{
    private CancellationTokenSource? _wideSearch;
    private WideCheat? _wideFound;
    private bool _released;

    /// <summary>There is a registered source: the button exists.</summary>
    public bool CanFindWide => _findWide is not null;

    [ObservableProperty] public partial bool IsFindingWide { get; private set; }

    /// <summary>What was found and what would come in; null while there is nothing to decide.</summary>
    [ObservableProperty] public partial string? WidePreview { get; private set; }

    [RelayCommand]
    private async Task FindWideAsync()
    {
        if (_findWide is null || _released) return;
        CloseWide();
        Notice = null;
        IsPasteOpen = false;
        using var search = _wideSearch = new CancellationTokenSource();
        IsFindingWide = true;
        try
        {
            var answer = await _findWide(search.Token);
            if (_released) return;
            if (search.IsCancellationRequested) Notice = Strings.Wide_Stopped;
            else Show(answer);
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
            if (!_released) Notice = Strings.Wide_Stopped;
        }
        catch (Exception e)
        {
            if (!_released) Notice = ErrorReporter.Banner(e, Strings.Wide_Failed);
        }
        finally
        {
            _wideSearch = null;
            IsFindingWide = false;
        }
    }

    [RelayCommand]
    private void StopWide() => _wideSearch?.Cancel();

    /// <summary>The plan is made again: the user may have changed the list while the preview was open.</summary>
    [RelayCommand]
    private void UseWide()
    {
        if (_wideFound is not { } found) return;
        CloseWide();
        var plan = CheatMerge.Plan(Result, found);
        if (WhyNot(plan.Kind) is { } reason) { Notice = reason; return; }
        foreach (var c in plan.ToAdd) Items.Add(ToItem(c));
        Selected = Items[^1];
        Notice = Strings.Wide_Added;
    }

    [RelayCommand]
    private void DropWide() => CloseWide();

    /// <summary>The window closed: stops a search and lets its answer change nothing. Can be called twice.</summary>
    public void Release()
    {
        _released = true;
        _wideSearch?.Cancel();
    }

    private void CloseWide()
    {
        _wideFound = null;
        WidePreview = null;
    }

    private void Show(WideCheatAnswer answer)
    {
        if (answer is not { Status: WideCheatStatus.Found, Cheat: { } cheat })
        {
            Notice = answer.Status switch
            {
                WideCheatStatus.NotInBase => Strings.Wide_NotInBase,
                WideCheatStatus.Offline => Strings.Wide_Offline,
                WideCheatStatus.SiteRefused => Strings.Wide_Refused,
                _ => Strings.Wide_NotACheat,
            };
            return;
        }
        var plan = CheatMerge.Plan(Result, cheat);
        if (WhyNot(plan.Kind) is { } reason) { Notice = reason; return; }
        _wideFound = cheat;
        WidePreview = string.Join("\n", PreviewLines(answer, cheat, plan));
    }

    private static string? WhyNot(CheatMergeKind kind) => kind switch
    {
        CheatMergeKind.AlreadyThere => Strings.Wide_AlreadyThere,
        CheatMergeKind.AlreadyInMaster => Strings.Wide_AlreadyInMaster,
        CheatMergeKind.TooMany => Strings.Wide_TooMany,
        _ => null,
    };

    private IEnumerable<string> PreviewLines(WideCheatAnswer answer, WideCheat cheat, CheatMergePlan plan)
    {
        var named = plan.ToAdd.Where(c => !CheatFile.IsMaster(c.Name)).ToList();
        var bringsMaster = named.Count < plan.ToAdd.Count;
        if (named.Count == 0) yield return Strings.Wide_WillAddMasterOnly;
        else
        {
            var line = string.Format(Format.Culture, Strings.Wide_WillAdd, string.Join("; ", named.Select(Describe)));
            yield return bringsMaster ? line + " " + Strings.Wide_WillAddMasterToo
                : plan.HookIn is { } holder ? line + " " + string.Format(Format.Culture, Strings.Wide_HookIn, holder)
                : plan.KeepsOwnMaster ? line + " " + Strings.Wide_KeepsMaster : line;
        }
        if (Items.Count > 0) yield return Strings.Wide_ListStays;

        if (answer.OldCopyFrom is { } day)
            yield return string.Format(Format.Culture, Strings.Wide_OldCopy, day.ToLocalTime().ToString("dd'/'MM'/'yyyy", Format.Culture));
        yield return answer.Match switch
        {
            DiscMatch.Same => Strings.Wide_SameDisc,
            DiscMatch.Different => Strings.Wide_OtherDisc,
            _ => Strings.Wide_UnknownDisc,
        };
        if (answer.HookMissing && bringsMaster) yield return Strings.Wide_HookMissing;
        yield return Strings.Wide_Risk;
        if (cheat.LeftOut.Count > 0) yield return string.Format(Format.Culture, Strings.Wide_LeftOut, string.Join(", ", cheat.LeftOut));
        if (_cheatsStartAlone) yield return Strings.Wide_StartsAlone;
        if (cheat.Authors.Count > 0) yield return string.Format(Format.Culture, Strings.Wide_Authors, string.Join("; ", cheat.Authors));
        yield return string.Format(Format.Culture, Strings.Wide_Source, _wideSource);
    }

    private static string Describe(Cheat c) => c.Codes.Count == 1
        ? string.Format(Format.Culture, Strings.Wide_ItemOne, c.Name)
        : string.Format(Format.Culture, Strings.Wide_ItemMany, c.Name, c.Codes.Count);
}
