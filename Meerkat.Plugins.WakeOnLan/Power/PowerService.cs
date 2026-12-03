using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.Waking;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.Power;

/// <summary>What is shut down: a group, or one machine.</summary>
public sealed record PowerTarget(bool IsGroup, string Id)
{
    public static PowerTarget Group(string id) => new(true, id);

    public static PowerTarget Machine(string id) => new(false, id);

    /// <summary>Under this the run of its shutdown program is kept.</summary>
    public string ShutdownKey => $"shutdown:{(IsGroup ? "group" : "machine")}:{Id}";

    /// <summary>Under this the run of its wake program is kept; only groups have one.</summary>
    public string WakeKey => $"wake:{(IsGroup ? "group" : "machine")}:{Id}";
}

/// <summary>How a target is shut down, as set up right now.</summary>
public sealed record ShutdownPlan(string Name, ProgramCommand Program, ProgramCommand? Check)
{
    /// <summary>What the user is asked.</summary>
    public WidgetActionConfirmation Confirmation(bool isGroup) => new(
        isGroup ? $"Shut down all of {Name}?" : $"Shut down {Name}?",
        $"Runs on this computer: {Program.Display()}",
        "Shut down");
}

/// <summary>What came of the last "Wake all" of a group.</summary>
public sealed class GroupWake
{
    private readonly List<string> _problems = [];
    private readonly List<WakeJob> _jobs = [];

    public bool IsSending { get; internal set; } = true;

    /// <summary>The names of the machines packets went out for.</summary>
    public IReadOnlyList<string> Sent => SentNames;

    internal List<string> SentNames { get; } = [];

    public IReadOnlyList<string> Problems => _problems;

    /// <summary>The waiting for those machines that are waited for.</summary>
    public IReadOnlyList<WakeJob> Jobs => _jobs;

    internal void Fail(string problem) => _problems.Add(problem);

    internal void Await(WakeJob job) => _jobs.Add(job);

    /// <summary>Which machines packets went out for.</summary>
    public string Summary =>
        IsSending ? "Sending …"
        : Sent.Count == 0 ? "No Wake-on-LAN packet was sent."
        : $"Wake-on-LAN packets sent for {string.Join(", ", Sent)}.";

    /// <summary>How many of those waited for have answered; null where none is.</summary>
    public string? Progress
    {
        get
        {
            if (_jobs.Count == 0)
            {
                return null;
            }

            var up = _jobs.Count(job => job.State == WakeJobState.Up);
            var waiting = _jobs.Count(job => job.State == WakeJobState.Waiting && !job.Cancellation.IsCancellationRequested);
            var missing = _jobs.Where(job => job.State == WakeJobState.TimedOut).Select(job => job.MachineName).ToList();
            var stopped = _jobs.Count - up - waiting - missing.Count;
            return $"{up} of {_jobs.Count} answered"
                + (waiting > 0 ? $", waiting for {waiting}" : string.Empty)
                + (missing.Count > 0 ? $", no answer from {string.Join(", ", missing)}" : string.Empty)
                + (stopped > 0 ? $", no longer waiting for {stopped}" : string.Empty)
                + ".";
        }
    }
}

/// <summary>
/// Wakes the groups and runs the shutdown programs of groups and machines. Nothing is shut down here by other
/// means than the program the user set up, and only when asked with exactly the command the user was shown.
/// </summary>
public sealed class PowerService(
    WakeSettingsSource settings,
    MachineRegistry machines,
    WakeService wake,
    ProgramService programs)
{
    private readonly Dictionary<string, GroupWake> _wakes = [];

    /// <summary>Raised when a "Wake all" moved on. What runs and what is waited for say so themselves.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the group or machine a run was kept for under this key is still set up.</summary>
    public bool IsThere(string key) =>
        settings.Groups.Select(group => PowerTarget.Group(group.Id))
            .Concat(machines.Machines.Select(machine => PowerTarget.Machine(machine.Id)))
            .Any(target => target.ShutdownKey == key || target.WakeKey == key);

    public GroupWake? WakeFor(string groupId) => _wakes.GetValueOrDefault(groupId);

    public void DismissWake(string groupId)
    {
        if (_wakes.GetValueOrDefault(groupId) is { IsSending: false })
        {
            _wakes.Remove(groupId);
            OnChanged();
        }
    }

    /// <summary>Null where no shutdown program is set up, or what it was set up for is gone.</summary>
    public ShutdownPlan? PlanFor(PowerTarget target)
    {
        if (target.IsGroup)
        {
            return settings.Group(target.Id) is { ShutdownProgram: { } program } group
                ? new ShutdownPlan(group.Name, program, group.CheckProgram)
                : null;
        }

        return machines.Find(target.Id) is { } machine && settings.For(target.Id).ShutdownProgram is { } own
            ? new ShutdownPlan(machine.DisplayName, own, null)
            : null;
    }

    /// <summary>Whether there is anything "Wake all" would do.</summary>
    public bool CanWakeAll(WakeGroupSettings group) => group.WakeProgram is not null || group.MachineIds.Any(wake.CanWake);

    /// <summary>Why "Wake all" is not possible right now; null if it is.</summary>
    public string? WakeRefusal(string groupId)
    {
        if (!wake.IsEnabled)
        {
            return "The Wake-on-LAN widget is switched off.";
        }

        if (settings.Group(groupId) is not { } group)
        {
            return "The group is no longer set up.";
        }

        var target = PowerTarget.Group(groupId);
        return group.MachineIds.Count == 0 && group.WakeProgram is null ? $"Nothing is chosen to be woken for {group.Name}."
            : programs.IsRunning(target.ShutdownKey) ? $"{group.Name} is being shut down. Wake it when that is over."
            : WakeFor(groupId) is { IsSending: true } || programs.IsRunning(target.WakeKey) ? $"{group.Name} is being woken already."
            : null;
    }

    /// <summary>
    /// Sends the packets for the machines of the group one after the other, in their order, and then runs the
    /// wake program if there is one. Ends when that program does; the machines are waited for on their own.
    /// </summary>
    public async Task<WidgetActionResult> WakeAllAsync(string groupId)
    {
        if (WakeRefusal(groupId) is { } refusal)
        {
            return WidgetActionResult.Failure(refusal);
        }

        var group = settings.Group(groupId)!;
        var report = new GroupWake();
        _wakes[groupId] = report;
        var target = PowerTarget.Group(groupId);
        programs.Dismiss(target.WakeKey);
        programs.Dismiss(target.ShutdownKey);
        OnChanged();

        ProgramRun? run = null;
        string? programFailure = null;
        try
        {
            foreach (var machineId in group.MachineIds)
            {
                if (machines.Find(machineId) is not { } machine)
                {
                    report.Fail("A machine of the group is no longer on the Machines page.");
                    continue;
                }

                // Not cancelled halfway: a group that is only half woken is of no use to anybody.
                var result = await wake.WakeAsync(machineId, CancellationToken.None);
                if (!result.Succeeded)
                {
                    report.Fail($"{machine.DisplayName}: {result.Detail ?? result.Message}");
                    continue;
                }

                report.SentNames.Add(machine.DisplayName);
                if (wake.JobFor(machineId) is { } job)
                {
                    report.Await(job);
                }
            }

            if (group.WakeProgram is { } program)
            {
                run = programs.Start(target.WakeKey, group.Name, ProgramPurpose.Wake, program);
            }
        }
        finally
        {
            report.IsSending = false;
            OnChanged();
        }

        if (run is not null)
        {
            await run.Completion;
            // The card shows the run of the program itself, so this is for whoever asked for the result only.
            programFailure = run.State == ProgramRunState.Failed ? run.Message : null;
        }

        List<string> said = [];
        if (group.MachineIds.Count > 0)
        {
            said.Add(report.Summary);
        }

        if (run is not null && programFailure is null)
        {
            said.Add(run.Message);
        }

        List<string> problems = [.. report.Problems];
        if (programFailure is not null)
        {
            problems.Add(programFailure);
        }

        return problems.Count == 0
            ? WidgetActionResult.Success(string.Join(' ', said))
            : WidgetActionResult.Failure($"{group.Name} was not woken completely", string.Join('\n', said.Concat(problems)));
    }

    /// <summary>
    /// Starts the shutdown program and returns at once. <paramref name="shown"/> is the command the user
    /// agreed to; if another one is set up by now, nothing is run.
    /// </summary>
    /// <returns>Why nothing was started, or the run.</returns>
    public (string? Refusal, ProgramRun? Run) StartShutdown(PowerTarget target, ProgramCommand shown)
    {
        if (!wake.IsEnabled)
        {
            return ("The Wake-on-LAN widget is switched off.", null);
        }

        if (PlanFor(target) is not { } plan)
        {
            return ("No shutdown program is set up for it any more. Nothing was run.", null);
        }

        if (!plan.Program.Equals(shown))
        {
            return ($"The shutdown program of {plan.Name} was changed after the question. Nothing was run; ask again.", null);
        }

        if (programs.IsRunning(target.ShutdownKey))
        {
            return ($"{plan.Name} is being shut down already.", null);
        }

        if (target.IsGroup && (WakeFor(target.Id) is { IsSending: true } || programs.IsRunning(target.WakeKey)))
        {
            return ($"{plan.Name} is still being woken. Shut it down when that is over.", null);
        }

        // Machines that are about to go off are no longer waited for.
        foreach (var machineId in target.IsGroup ? settings.Group(target.Id)!.MachineIds : [target.Id])
        {
            wake.StopWaiting(machineId);
            wake.Dismiss(machineId);
        }

        if (target.IsGroup)
        {
            DismissWake(target.Id);
            programs.Dismiss(target.WakeKey);
        }

        return (null, programs.Start(target.ShutdownKey, plan.Name, ProgramPurpose.ShutDown, plan.Program));
    }

    /// <summary>
    /// The same, followed to its end. Cancelling stops the following only: the program is left to finish.
    /// </summary>
    public async Task<WidgetActionResult> ShutDownAsync(PowerTarget target, ProgramCommand shown, CancellationToken cancellationToken)
    {
        var (refusal, run) = StartShutdown(target, shown);
        if (run is null)
        {
            return WidgetActionResult.Failure(refusal!);
        }

        await run.Completion.WaitAsync(cancellationToken);
        var output = run.Output.Length > 0 ? run.Output : null;
        return new WidgetActionResult(run.State == ProgramRunState.Succeeded, run.Message, output);
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
