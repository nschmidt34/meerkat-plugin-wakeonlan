using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Plugins.WakeOnLan.Power;
using Meerkat.Plugins.WakeOnLan.Programs;

namespace Meerkat.Plugins.WakeOnLan.ViewModels;

/// <summary>
/// Shutting down a group or a machine: the question, with what the check program wrote, and the program once
/// it was agreed to. There is no way to run the program but through the question.
/// </summary>
public sealed partial class ShutdownViewModel(PowerService power, ProgramService programs, PowerTarget target) : ObservableObject
{
    // The command that is being asked about, which is the one that gets run.
    private ProgramCommand? _asked;
    private CancellationTokenSource? _check;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAsk))]
    private bool _isAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAsk))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _isAsking;

    [ObservableProperty]
    private string _question = string.Empty;

    [ObservableProperty]
    private string _detail = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    private bool _isChecking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckProblem))]
    private string? _checkProblem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckOutput))]
    private string? _checkOutput;

    [ObservableProperty]
    private string _confirmText = "Shut down";

    /// <summary>Why nothing was run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string? _problem;

    /// <summary>The program that is set up cannot be run as things are.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgramWarning))]
    private string? _programWarning;

    public ProgramRunViewModel Run { get; } = new(programs, target.ShutdownKey);

    /// <summary>Whether the button that asks is of use: not while it asks or the program runs.</summary>
    public bool CanAsk => IsAvailable && !IsAsking && !Run.IsRunning;

    public bool HasCheckProblem => CheckProblem is not null;

    public bool HasCheckOutput => !string.IsNullOrEmpty(CheckOutput);

    public bool HasProblem => Problem is not null;

    public bool HasProgramWarning => ProgramWarning is not null;

    /// <summary>The check that runs for the question.</summary>
    internal Task Checking { get; private set; } = Task.CompletedTask;

    public void Show()
    {
        var plan = power.PlanFor(target);
        IsAvailable = plan is not null;
        ProgramWarning = plan is null || programs.CanRun(plan.Program.Program) ? null : $"There is no program that can be run at {plan.Program.Program}.";

        // A question about a command that is no longer set up is withdrawn.
        if (IsAsking && !Equals(plan?.Program, _asked))
        {
            Cancel();
        }

        Run.Show();
        OnPropertyChanged(nameof(CanAsk));
    }

    /// <summary>Puts the question, and runs the check program for it. Nothing is shut down by this.</summary>
    [RelayCommand]
    public void Ask()
    {
        Problem = null;
        if (programs.IsRunning(target.ShutdownKey))
        {
            return;
        }

        if (power.PlanFor(target) is not { } plan)
        {
            Problem = "No shutdown program is set up.";
            return;
        }

        // Asked again while it asks, the check is run anew: it may be old by now.
        Cancel();
        var confirmation = plan.Confirmation(target.IsGroup);
        _asked = plan.Program;
        Question = confirmation.Question;
        Detail = confirmation.Detail;
        ConfirmText = confirmation.ConfirmText;
        IsAsking = true;
        if (plan.Check is { } check)
        {
            Checking = CheckAsync(check);
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        _check?.Cancel();
        _check = null;
        _asked = null;
        IsAsking = false;
        IsChecking = false;
        CheckProblem = null;
        CheckOutput = null;
    }

    private bool CanConfirm() => IsAsking && !IsChecking;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        if (_asked is not { } command || !CanConfirm())
        {
            return;
        }

        Cancel();
        Problem = power.StartShutdown(target, command).Refusal;
        Show();
    }

    private async Task CheckAsync(ProgramCommand command)
    {
        var cancellation = _check = new CancellationTokenSource();
        IsChecking = true;
        try
        {
            var result = await programs.CheckAsync(command, cancellation.Token);
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            CheckProblem = result.Problem;
            CheckOutput = result.Output.Length > 0 ? result.Output
                : result.Problem is null ? "The check wrote nothing."
                : null;
            if (result.Problem is not null)
            {
                ConfirmText = "Shut down anyway";
            }

            IsChecking = false;
        }
        catch (OperationCanceledException)
        {
            // The question was withdrawn, or put anew.
        }
    }
}
