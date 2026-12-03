using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Net;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.Waking;

public enum WakeJobState
{
    Waiting,
    Up,
    TimedOut,
    Stopped,
}

/// <summary>Waiting for one machine to answer after the packet was sent.</summary>
public sealed class WakeJob(string machineId, string machineName, TimeSpan limit)
{
    public string MachineId { get; } = machineId;

    public string MachineName { get; } = machineName;

    public TimeSpan Limit { get; } = limit;

    public TimeSpan Elapsed { get; internal set; }

    public WakeJobState State { get; internal set; }

    public DateTimeOffset EndedAt { get; internal set; }

    /// <summary>Why the last check could not even be tried, where that is the case.</summary>
    public string? Problem { get; internal set; }

    internal CancellationTokenSource Cancellation { get; } = new();

    /// <summary>Over once the waiting is.</summary>
    internal Task Completion { get; set; } = Task.CompletedTask;

    public static string Duration(TimeSpan time) => time.ToString(@"m\:ss", CultureInfo.InvariantCulture);
}

/// <summary>
/// Sends the magic packet for a machine, from this computer or through a relay, and then watches whether
/// the machine comes up. Everything happens on the UI thread, which calls it.
/// </summary>
public sealed class WakeService(
    WakeSettingsSource settings,
    MachineRegistry machines,
    ISshClient ssh,
    IPacketSender sender,
    WakeLog log,
    TimeProvider time,
    Func<TimeSpan, CancellationToken, Task> delay)
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);

    // How long the card about a machine that did not come up stays unless dismissed.
    internal static readonly TimeSpan AlertLifetime = TimeSpan.FromMinutes(15);

    private readonly Dictionary<string, WakeJob> _jobs = [];

    /// <summary>Raised when a waiting started, moved on or ended.</summary>
    public event EventHandler? Changed;

    /// <summary>Off while the widget is switched off; then nothing is offered for the machines.</summary>
    public bool IsEnabled { get; set; }

    public IReadOnlyList<WakeJob> Jobs => [.. _jobs.Values];

    /// <summary>One card per machine that did not come up.</summary>
    public IReadOnlyList<WidgetAlert> Alerts =>
    [
        .. _jobs.Values.Where(job => job.State == WakeJobState.TimedOut).Select(job => new WidgetAlert(
            WidgetSeverity.Warning,
            $"{job.MachineName} did not come up",
            $"No answer over SSH within {WakeJob.Duration(job.Limit)} of the Wake-on-LAN packet.",
            job.EndedAt)
        {
            Prominent = true,
        }),
    ];

    public WakeJob? JobFor(string machineId) => _jobs.GetValueOrDefault(machineId);

    public bool CanWake(string machineId) =>
        machines.Find(machineId) is not null && MagicPacket.TryParseMacAddress(settings.For(machineId).MacAddress, out _);

    /// <summary>Sends the packet and, if so set up, starts waiting for the machine. Does not wait itself.</summary>
    public async Task<WidgetActionResult> WakeAsync(string machineId, CancellationToken cancellationToken)
    {
        if (machines.Find(machineId) is not { } machine)
        {
            return WidgetActionResult.Failure("The machine is no longer on the Machines page.");
        }

        // A new attempt replaces the one before and what it had to say.
        Forget(machineId);
        var entry = settings.For(machineId);
        var sending = await SendAsync(machine, entry, cancellationToken);
        if (sending.Problem is { } problem)
        {
            log.Add(machine.DisplayName, $"Wake-on-LAN failed: {problem}", isFailure: true);
            return WidgetActionResult.Failure($"{machine.DisplayName} could not be woken", problem);
        }

        log.Add(machine.DisplayName, sending.Description);
        if (entry.WaitSeconds > 0 && IsEnabled)
        {
            StartWaiting(machine, TimeSpan.FromSeconds(entry.WaitSeconds));
        }

        return WidgetActionResult.Success($"Wake-on-LAN packet sent to {sending.Destination}.");
    }

    /// <summary>Sends the packet as for waking, to try the settings: nothing is waited for.</summary>
    public async Task<WidgetActionResult> SendTestAsync(string machineId, CancellationToken cancellationToken)
    {
        if (machines.Find(machineId) is not { } machine)
        {
            return WidgetActionResult.Failure("The machine is no longer on the Machines page.");
        }

        var sending = await SendAsync(machine, settings.For(machineId), cancellationToken);
        if (sending.Problem is { } problem)
        {
            log.Add(machine.DisplayName, $"Test failed: {problem}", isFailure: true);
            return WidgetActionResult.Failure("The test packet could not be sent.", problem);
        }

        log.Add(machine.DisplayName, $"Test: {sending.Description}");
        return WidgetActionResult.Success($"{sending.Description} Whether the machine got it cannot be told from here.");
    }

    public void StopWaiting(string machineId)
    {
        if (_jobs.GetValueOrDefault(machineId) is { State: WakeJobState.Waiting } job)
        {
            job.Cancellation.Cancel();
            End(job, WakeJobState.Stopped);
        }
    }

    /// <summary>Removes what a finished waiting still shows.</summary>
    public void Dismiss(string machineId)
    {
        if (_jobs.GetValueOrDefault(machineId) is { State: not WakeJobState.Waiting })
        {
            Forget(machineId);
        }
    }

    public void StopAll()
    {
        foreach (var machineId in _jobs.Keys.ToList())
        {
            Forget(machineId);
        }
    }

    private void Forget(string machineId)
    {
        if (_jobs.Remove(machineId, out var job))
        {
            job.Cancellation.Cancel();
            OnChanged();
        }
    }

    private async Task<Sending> SendAsync(SshMachine machine, WakeMachineSettings entry, CancellationToken cancellationToken)
    {
        if (!MagicPacket.TryParseMacAddress(entry.MacAddress, out var mac))
        {
            return Sending.Failed(string.IsNullOrWhiteSpace(entry.MacAddress) ? "No MAC address is entered." : $"'{entry.MacAddress}' is not a MAC address.");
        }

        if (!MagicPacket.TryParseBroadcastAddress(entry.BroadcastAddress, out var broadcast))
        {
            return Sending.Failed($"'{entry.BroadcastAddress}' is not a broadcast address.");
        }

        try
        {
            return string.IsNullOrEmpty(entry.RelayMachineId)
                ? await SendFromHereAsync(entry, mac, broadcast, cancellationToken)
                : await SendThroughRelayAsync(machine, entry, mac, broadcast, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Sending.Failed(exception.Message);
        }
    }

    private async Task<Sending> SendFromHereAsync(WakeMachineSettings entry, PhysicalAddress mac, IPAddress broadcast, CancellationToken cancellationToken)
    {
        byte[] password = [];
        if (entry.HasPassword && !MagicPacket.TryParsePassword(settings.ReadPassword(entry.MachineId), out password))
        {
            return Sending.Failed("The SecureOn password is not in the secret store; enter it again.");
        }

        var packet = MagicPacket.Build(mac, password);
        var destination = new IPEndPoint(broadcast, entry.Port);
        for (var sent = 0; sent < entry.Packets; sent++)
        {
            if (sent > 0)
            {
                await delay(TimeSpan.FromMilliseconds(entry.IntervalMilliseconds), cancellationToken);
            }

            await sender.SendAsync(packet, destination, cancellationToken);
        }

        return Sending.Done(entry, mac, broadcast.ToString(), password.Length > 0 ? " with the SecureOn password" : string.Empty);
    }

    private async Task<Sending> SendThroughRelayAsync(
        SshMachine machine,
        WakeMachineSettings entry,
        PhysicalAddress mac,
        IPAddress broadcast,
        CancellationToken cancellationToken)
    {
        if (entry.RelayMachineId == machine.Id)
        {
            return Sending.Failed("A machine cannot be its own relay.");
        }

        if (machines.Find(entry.RelayMachineId!) is not { } relay)
        {
            return Sending.Failed("The relay is no longer on the Machines page.");
        }

        if (entry.HasPassword)
        {
            return Sending.Failed("A SecureOn password cannot be sent through a relay: it would show there in the process list.");
        }

        var command = RelayCommand.Build(mac, broadcast, entry.Port, entry.Packets, entry.IntervalMilliseconds);
        var result = await ssh.RunAsync(machines.GetTarget(relay), command, HostKeyPolicy.Strict, cancellationToken);
        if (result.ExitCode == 0 && result.Output.Contains(RelayCommand.SentMarker, StringComparison.Ordinal))
        {
            return Sending.Done(entry, mac, $"{broadcast} through {relay.DisplayName}", string.Empty);
        }

        return Sending.Failed(result.ExitCode switch
        {
            SshFailure.ConnectionFailedExitCode => $"The relay {relay.DisplayName} could not be reached: {SshFailure.Classify(result.Error).Message}",
            127 => $"python3 was not found on the relay {relay.DisplayName}.",
            _ => $"The relay {relay.DisplayName} could not send the packet: {LastLine(result.Error) ?? $"exit code {result.ExitCode}"}",
        });
    }

    private static string? LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();

    private void StartWaiting(SshMachine machine, TimeSpan limit)
    {
        // Another Wake may have started one while this one was still sending.
        Forget(machine.Id);
        var job = new WakeJob(machine.Id, machine.DisplayName, limit);
        _jobs[machine.Id] = job;
        OnChanged();
        job.Completion = WaitAsync(job);
    }

    private async Task WaitAsync(WakeJob job)
    {
        var cancellationToken = job.Cancellation.Token;
        var started = time.GetTimestamp();
        var nextCheck = CheckEvery;
        Task<bool>? check = null;
        try
        {
            while (true)
            {
                await delay(Tick, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                job.Elapsed = time.GetElapsedTime(started);

                // A check may take longer than a tick; the progress goes on meanwhile.
                if (check is { IsCompleted: true })
                {
                    if (await check)
                    {
                        End(job, WakeJobState.Up);
                        return;
                    }

                    check = null;
                }

                if (job.Elapsed >= job.Limit)
                {
                    End(job, WakeJobState.TimedOut);
                    await job.Cancellation.CancelAsync();
                    return;
                }

                if (check is null && job.Elapsed >= nextCheck)
                {
                    nextCheck = job.Elapsed + CheckEvery;
                    check = AnswersAsync(job, cancellationToken);
                }

                OnChanged();
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped, replaced, or the widget was switched off.
        }
    }

    // A machine that refuses to sign in or shows another key has answered all the same.
    private async Task<bool> AnswersAsync(WakeJob job, CancellationToken cancellationToken)
    {
        if (machines.Find(job.MachineId) is not { } machine)
        {
            return false;
        }

        try
        {
            var result = await ssh.RunAsync(machines.GetTarget(machine), "exit", HostKeyPolicy.Strict, cancellationToken);
            job.Problem = null;
            return result.ExitCode != SshFailure.ConnectionFailedExitCode
                || SshFailure.Classify(result.Error).Kind != SshFailureKind.Unreachable;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            job.Problem = exception.Message;
            return false;
        }
    }

    private void End(WakeJob job, WakeJobState state)
    {
        job.State = state;
        job.EndedAt = time.GetLocalNow();
        var (text, isFailure) = state switch
        {
            WakeJobState.Up => ($"Answered {WakeJob.Duration(job.Elapsed)} after the packet.", false),
            WakeJobState.TimedOut => ($"No answer within {WakeJob.Duration(job.Limit)}.{(job.Problem is null ? string.Empty : $" {job.Problem}")}", true),
            _ => ($"Stopped waiting after {WakeJob.Duration(job.Elapsed)}.", false),
        };
        log.Add(job.MachineName, text, isFailure);
        OnChanged();
        if (state == WakeJobState.TimedOut)
        {
            _ = ExpireAsync(job);
        }
    }

    private async Task ExpireAsync(WakeJob job)
    {
        await delay(AlertLifetime, CancellationToken.None);
        if (_jobs.GetValueOrDefault(job.MachineId) == job)
        {
            Forget(job.MachineId);
        }
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <param name="Destination">Where the packet went.</param>
    /// <param name="Description">The same in full, for the log and the test.</param>
    private sealed record Sending(string Destination, string Description, string? Problem)
    {
        public static Sending Failed(string problem) => new(string.Empty, string.Empty, problem);

        public static Sending Done(WakeMachineSettings entry, PhysicalAddress mac, string destination, string password) => new(
            destination,
            $"Sent {(entry.Packets == 1 ? "1 magic packet" : $"{entry.Packets} magic packets")} for {MagicPacket.Format(mac)}{password} to {destination}, port {entry.Port}.",
            null);
    }
}
