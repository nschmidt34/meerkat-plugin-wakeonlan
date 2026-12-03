using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Waking;

namespace Meerkat.Plugins.WakeOnLan.ViewModels;

/// <summary>A program that runs or ran, as a card shows it.</summary>
public sealed partial class ProgramRunViewModel(ProgramService programs, string key) : ObservableObject
{
    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isFailure;

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutput))]
    private string _output = string.Empty;

    public bool HasOutput => Output.Length > 0;

    public void Show()
    {
        var run = programs.RunFor(key);
        IsShown = run is not null;
        IsRunning = run?.State == ProgramRunState.Running;
        IsFailure = run?.State == ProgramRunState.Failed;
        Text = run is null ? string.Empty
            : run.State == ProgramRunState.Running ? $"{run.Message} {WakeJob.Duration(run.Elapsed)}"
            : run.Message;
        Output = run is { State: not ProgramRunState.Running } ? run.Output : string.Empty;
    }

    [RelayCommand]
    private void Dismiss() => programs.Dismiss(key);
}
