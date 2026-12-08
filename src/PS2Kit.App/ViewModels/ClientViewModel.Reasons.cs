using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PS2Kit.App.ViewModels;

/// <summary>"Atualizar pendrive": what the empty lists say and why "Próximo" and "Começar" are off.</summary>
public sealed partial class ClientViewModel
{
    /// <summary>Over the games of the library when none is listed (the loading bar or the banner already explain the other cases); empty otherwise.</summary>
    public string ResultsEmptyText =>
        Results.Count > 0 || LoadingText is not null || LibraryMessage is not null ? ""
        : _rows.Count == 0 ? Strings.Client_ResultsEmptyNoLibrary
        : !string.IsNullOrWhiteSpace(Query) ? Strings.Client_ResultsEmptyQuery
        : Strings.Client_ResultsEmptyFilter;

    /// <summary>Over "No pendrive" in "Manter alguns" when the stick has no game; empty otherwise.</summary>
    public string KeepEmptyText => Keep.Count == 0 ? Strings.Client_KeepEmpty : "";

    /// <summary>Why "Próximo" is off (the same conditions as <c>CanNext</c>); empty when it works.</summary>
    public string NextDisabledReason
    {
        get
        {
            if (CanNext()) return "";
            if (IsBusy) return Strings.Reason_Busy;
            return Step switch
            {
                ClientStep.Read => Target is null ? Strings.Reason_NoDrive : Strings.Reason_ClientReading,
                ClientStep.Choose when Mode is null => Strings.Reason_ClientChooseMode,
                ClientStep.Choose => ChooseProblems.FirstOrDefault() ?? Strings.Reason_ClientChooseGames,
                _ => Strings.Reason_ClientNotReady,
            };
        }
    }

    /// <summary>Why "Começar" is off (the same conditions as <c>CanStart</c>); empty when it works.</summary>
    public string StartDisabledReason
    {
        get
        {
            if (CanStart()) return "";
            if (IsBusy || IsRunning || IsLocked) return Strings.Reason_Busy;
            if (Target is null) return Strings.Reason_NoDrive;
            if (Plan is { Problems.Count: > 0 } plan) return plan.Problems[0];
            if (Plan is { Formats: true })
            {
                if (SelectedBackup is not { WhyNot: null }) return BackupProblem ?? Strings.Reason_ClientChooseBackup;
                if (!Confirmed) return Strings.Reason_ClientConfirm;
            }
            return Strings.Reason_ClientNotReady;
        }
    }

    private void WatchReasons()
    {
        NextCommand.CanExecuteChanged += (_, _) => OnPropertyChanged(nameof(NextDisabledReason));
        StartCommand.CanExecuteChanged += (_, _) => OnPropertyChanged(nameof(StartDisabledReason));
        Results.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ResultsEmptyText));
        Keep.CollectionChanged += (_, _) => OnPropertyChanged(nameof(KeepEmptyText));
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        switch (e.PropertyName)
        {
            case nameof(LoadingText) or nameof(LibraryMessage) or nameof(Query):
                OnPropertyChanged(nameof(ResultsEmptyText));
                break;
            case nameof(ChooseProblems) or nameof(Mode) or nameof(Step) or nameof(Target) or nameof(Plan) or nameof(BackupProblem) or nameof(IsBusy):
                OnPropertyChanged(nameof(NextDisabledReason));
                OnPropertyChanged(nameof(StartDisabledReason));
                break;
        }
    }
}
