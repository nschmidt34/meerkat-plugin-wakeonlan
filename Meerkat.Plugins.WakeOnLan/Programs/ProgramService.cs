using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Waking;

namespace Meerkat.Plugins.WakeOnLan.Programs;

public enum ProgramPurpose
{
    Wake,
    ShutDown,
}

public enum ProgramRunState
{
    Running,
    Succeeded,
    Failed,
}

/// <summary>One run of a program for a group or a machine.</summary>
public sealed class ProgramRun(string key, string subject, ProgramPurpose purpose, ProgramCommand command)
{
    public string Key { get; } = key;

    /// <summary>The name of the group or machine it is run for.</summary>
    public string Subject { get; } = subject;

    public ProgramPurpose Purpose { get; } = purpose;

    public ProgramCommand Command { get; } = command;

    public ProgramRunState State { get; internal set; }

    public TimeSpan Elapsed { get; internal set; }

    public DateTimeOffset EndedAt { get; internal set; }

    /// <summary>What is going on, or how it ended.</summary>
    public string Message { get; internal set; } = string.Empty;

    /// <summary>The last lines the program wrote, or why it could not be started.</summary>
    public string Output { get; internal set; } = string.Empty;

    /// <summary>Over once the program is.</summary>
    public Task Completion { get; internal set; } = Task.CompletedTask;
}

/// <summary>What the check program said before a shutdown.</summary>
/// <param name="Problem">Why it cannot be relied on; null when it ran and ended well.</param>
public sealed record ProgramCheck(string? Problem, string Output);

/// <summary>
/// Runs the programs and keeps what came of them until it is dismissed. Everything happens on the UI thread,
/// which calls it. A program that runs is never ended by the widget, except for a check.
/// </summary>
public sealed class ProgramService(
    IProgramRunner runner,
    WakeLog log,
    TimeProvider time,
    Func<TimeSpan, CancellationToken, Task> delay)
{
    internal static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly Dictionary<string, ProgramRun> _runs = [];

    /// <summary>Raised when a program started, ran on or ended.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<ProgramRun> Runs => [.. _runs.Values];

    /// <summary>A card per program that failed, until that is dismissed.</summary>
    /// <param name="isThere">Whether there is still a card on which the run of a key can be dismissed.</param>
    public IReadOnlyList<WidgetAlert> Alerts(Func<string, bool> isThere) =>
    [
        .. _runs.Values.Where(run => run.State == ProgramRunState.Failed && isThere(run.Key)).Select(run => new WidgetAlert(
            WidgetSeverity.Warning,
            run.Purpose == ProgramPurpose.ShutDown ? $"Shutting down {run.Subject} failed" : $"Waking {run.Subject} failed",
            run.Message,
            run.EndedAt)
        {
            Prominent = true,
        }),
    ];

    public ProgramRun? RunFor(string key) => _runs.GetValueOrDefault(key);

    public bool IsRunning(string key) => RunFor(key)?.State == ProgramRunState.Running;

    public bool CanRun(string program) => runner.CanRun(program);

    /// <summary>Starts the program and returns at once. Whoever calls has seen that none runs under the key.</summary>
    public ProgramRun Start(string key, string subject, ProgramPurpose purpose, ProgramCommand command)
    {
        if (IsRunning(key))
        {
            throw new InvalidOperationException("A program is running already.");
        }

        var run = new ProgramRun(key, subject, purpose, command);
        _runs[key] = run;
        var what = purpose == ProgramPurpose.ShutDown ? "Shutting down" : "Waking";

        RunningProgram program;
        try
        {
            program = runner.Start(command);
        }
        catch (Exception exception)
        {
            run.Output = exception.Message;
            End(run, ProgramRunState.Failed, $"{command.Name()} could not be started.");
            return run;
        }

        // Only the name of the program goes into the log: arguments and output may hold what is private.
        run.Message = $"{command.Name()} is running …";
        log.Add(subject, $"{what}: started {command.Name()}.");
        OnChanged();
        run.Completion = FollowAsync(run, program.Exit);
        return run;
    }

    /// <summary>Runs the check program and waits for it, for a limited time.</summary>
    public async Task<ProgramCheck> CheckAsync(ProgramCommand command, CancellationToken cancellationToken)
    {
        RunningProgram program;
        try
        {
            program = runner.Start(command);
        }
        catch (Exception exception)
        {
            return new ProgramCheck("The check could not be started.", exception.Message);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var first = await Task.WhenAny(program.Exit, delay(CheckTimeout, timeout.Token));
        if (first != program.Exit)
        {
            program.End();
            cancellationToken.ThrowIfCancellationRequested();
            return new ProgramCheck($"The check did not finish within {WakeJob.Duration(CheckTimeout)} and was ended.", string.Empty);
        }

        timeout.Cancel();
        try
        {
            var exit = await program.Exit;
            return new ProgramCheck(exit.ExitCode == 0 ? null : $"The check {Ending(exit.ExitCode)}.", exit.Output);
        }
        catch (Exception exception)
        {
            return new ProgramCheck("The check failed.", exception.Message);
        }
    }

    /// <summary>Removes what a finished run still shows.</summary>
    public void Dismiss(string key)
    {
        if (RunFor(key) is { State: not ProgramRunState.Running })
        {
            _runs.Remove(key);
            OnChanged();
        }
    }

    private static string Ending(int exitCode) =>
        exitCode < 0 ? "ended in a way that cannot be told" : $"failed with exit code {exitCode}";

    private async Task FollowAsync(ProgramRun run, Task<ProgramExit> exit)
    {
        var started = time.GetTimestamp();
        using var ticking = new CancellationTokenSource();
        while (!exit.IsCompleted)
        {
            await Task.WhenAny(exit, delay(Tick, ticking.Token));
            run.Elapsed = time.GetElapsedTime(started);
            if (!exit.IsCompleted)
            {
                OnChanged();
            }
        }

        ticking.Cancel();
        run.Elapsed = time.GetElapsedTime(started);
        var after = $"after {WakeJob.Duration(run.Elapsed)}";
        try
        {
            var result = await exit;
            run.Output = result.Output;
            if (result.ExitCode == 0)
            {
                // That the program ended well is all that is known; whether the machines are off is not.
                End(run, ProgramRunState.Succeeded, $"{run.Command.Name()} finished {after} without reporting an error.");
            }
            else
            {
                End(run, ProgramRunState.Failed, $"{run.Command.Name()} {Ending(result.ExitCode)} {after}.");
            }
        }
        catch (Exception exception)
        {
            run.Output = exception.Message;
            End(run, ProgramRunState.Failed, $"{run.Command.Name()} could not be followed to its end.");
        }
    }

    private void End(ProgramRun run, ProgramRunState state, string message)
    {
        run.State = state;
        run.Message = message;
        run.EndedAt = time.GetLocalNow();
        log.Add(run.Subject, $"{(run.Purpose == ProgramPurpose.ShutDown ? "Shutting down" : "Waking")}: {message}", state == ProgramRunState.Failed);
        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
