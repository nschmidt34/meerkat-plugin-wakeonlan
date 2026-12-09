using System.Net;
using System.Text.Json;
using Meerkat.Abstractions;
using Meerkat.Abstractions.Notes;
using Meerkat.Plugins.WakeOnLan.Net;
using Meerkat.Plugins.WakeOnLan.Power;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.ViewModels;
using Meerkat.Plugins.WakeOnLan.Waking;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.Tests;

internal sealed class FakeOverlay : IOverlayState, IOverlayCommands
{
    public bool IsVisible { get; private set; } = true;

    public bool IsPanelOpen { get; private set; }

    public string PanelHotkeyText => "Ctrl+Alt+M";

    public int SettingsOpened { get; private set; }

    public List<string> Shown { get; } = [];

    public event EventHandler? Changed;

    public void Set(bool isVisible, bool isPanelOpen)
    {
        IsVisible = isVisible;
        IsPanelOpen = isPanelOpen;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void OpenSettings() => SettingsOpened++;

    // As the shell does it: the panel opens on the page of the widget.
    public void ShowWidget(string widgetId)
    {
        Shown.Add(widgetId);
        Set(isVisible: true, isPanelOpen: true);
    }

    public void OpenUrl(Uri url)
    {
    }
}

/// <summary>
/// What Meerkat opens to a plugin for the machines of the shared list: collects the actions added through it and
/// answers for a machine as the shell does, so that a widget that shows machines can be given this.
/// </summary>
internal sealed class FakeApp : IMeerkatApp, IMeerkatMachines, IMachineActions
{
    /// <summary>The name a plugin has in the menu of a machine.</summary>
    public const string Owner = "Meerkat.Plugins.WakeOnLan";

    private readonly List<MachineAction> _added = [];

    public event EventHandler? Changed;

    public IMeerkatReports Reports => throw new NotSupportedException();

    public IMeerkatNotes Notes => throw new NotSupportedException();

    public IMeerkatMachines Machines => this;

    public IMachineActions Actions => this;

    /// <summary>Everything that was added and is not taken back.</summary>
    public IReadOnlyList<MachineAction> Added => _added;

    public IDisposable Add(MachineAction action)
    {
        var known = _added.FindIndex(other => other.Id == action.Id);
        if (known >= 0)
        {
            _added[known] = action;
        }
        else
        {
            _added.Add(action);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return new Withdrawal(() =>
        {
            if (_added.Remove(action))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    /// <summary>Raised as the shell does when a widget reported a change.</summary>
    public void Refresh() => Changed?.Invoke(this, EventArgs.Empty);

    public IReadOnlyList<WidgetMachineActionOffer> ActionsFor(WidgetMachine machine) =>
        [.. _added.Where(action => action.AppliesTo?.Invoke(machine) ?? true).Select(action => new WidgetMachineActionOffer(Owner, Bind(action, machine)))];

    /// <summary>The actions for a machine as a widget that shows it sees them.</summary>
    public IReadOnlyList<WidgetMachineAction> For(WidgetMachine machine) => [.. ActionsFor(machine).Select(offer => offer.Action)];

    private static WidgetMachineAction Bind(MachineAction action, WidgetMachine machine) => new()
    {
        Id = action.Id,
        Title = action.Label,
        ShowOnOfflineCard = action.ShowOnOfflineCard,
        SearchTitle = action.SearchLabel,
        Confirm = action.Confirm is { } confirm ? choice => confirm(machine, choice) : null,
        RunningText = action.RunningText is { } runningText ? choice => runningText(machine, choice) : null,
        Run = (choice, cancellationToken) => action.Run(machine, choice, cancellationToken),
    };

    private sealed class Withdrawal(Action withdraw) : IDisposable
    {
        public void Dispose() => withdraw();
    }
}

/// <summary>Keeps the settings as JSON, as the application does, and the secrets apart from them.</summary>
internal sealed class FakeStore : IWidgetSettingsStore, IWidgetSecretStore
{
    public Dictionary<string, string> Settings { get; } = [];

    public Dictionary<string, string> Secrets { get; } = [];

    public List<string> Saved { get; } = [];

    public event EventHandler? Reloaded;

    public void Reload() => Reloaded?.Invoke(this, EventArgs.Empty);

    public T Load<T>(string widgetId)
        where T : class, new() => Settings.TryGetValue(widgetId, out var json) ? JsonSerializer.Deserialize<T>(json) ?? new T() : new T();

    public void Save<T>(string widgetId, T settings)
        where T : class
    {
        Saved.Add(widgetId);
        Settings[widgetId] = JsonSerializer.Serialize(settings);
    }

    public string? Read(string key) => Secrets.GetValueOrDefault(key);

    public void Write(string key, string secret) => Secrets[key] = secret;

    public void Delete(string key) => Secrets.Remove(key);
}

/// <summary>Answers as told. Nothing is ever run or reached: the commands are only written down.</summary>
internal sealed class FakeSsh : ISshClient
{
    public List<(SshTarget Target, string Command, HostKeyPolicy Policy)> Calls { get; } = [];

    public Func<SshTarget, string, SshResult> Respond { get; set; } = (_, _) => NoAnswer;

    public static SshResult NoAnswer => Answer(255, error: "ssh: connect to host tower port 22: Connection timed out");

    public static SshResult Answer(int exitCode, string output = "", string error = "") => new(exitCode, output, error, TimeSpan.FromMilliseconds(20));

    public Task<SshResult> RunAsync(SshTarget target, string command, HostKeyPolicy policy, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add((target, command, policy));
        return Task.FromResult(Respond(target, command));
    }

    public IAsyncEnumerable<SshOutputLine> StreamAsync(SshTarget target, string command, HostKeyPolicy policy, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task ForgetHostKeyAsync(SshTarget target, CancellationToken cancellationToken) => throw new NotSupportedException();

    public void OpenTerminal(SshTarget target) => throw new NotSupportedException();
}

/// <summary>Takes the packets instead of a network: no test sends one anywhere.</summary>
internal sealed class FakeSender : IPacketSender
{
    public List<(byte[] Packet, IPEndPoint Destination)> Sent { get; } = [];

    public Exception? Failure { get; set; }

    public Task SendAsync(byte[] packet, IPEndPoint destination, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            return Task.FromException(Failure);
        }

        Sent.Add(([.. packet], destination));
        return Task.CompletedTask;
    }
}

/// <summary>A program that was asked to run: it runs until a test says how it ended.</summary>
internal sealed class FakeRun(ProgramCommand command)
{
    private readonly TaskCompletionSource<ProgramExit> _exit = new();

    public ProgramCommand Command { get; } = command;

    public bool WasEnded { get; private set; }

    public Task<ProgramExit> Exit => _exit.Task;

    public void Finish(int exitCode = 0, string output = "") => _exit.SetResult(new ProgramExit(exitCode, output));

    public void End() => WasEnded = true;
}

/// <summary>Takes the programs instead of the computer: no test starts one through a widget.</summary>
internal sealed class FakePrograms : IProgramRunner
{
    public List<FakeRun> Started { get; } = [];

    public Exception? Failure { get; set; }

    /// <summary>Paths at which there is nothing to run.</summary>
    public HashSet<string> Missing { get; } = [];

    /// <summary>What a program does as soon as it is started; by default it goes on running.</summary>
    public Action<FakeRun>? OnStart { get; set; }

    public RunningProgram Start(ProgramCommand command)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        var run = new FakeRun(command);
        Started.Add(run);
        OnStart?.Invoke(run);
        return new RunningProgram(run.Exit, run.End);
    }

    public bool CanRun(string program) => !Missing.Contains(program);
}

/// <summary>Time that passes only when a test says so; short pauses between packets pass at once.</summary>
internal sealed class ManualClock : TimeProvider
{
    private readonly List<(DateTimeOffset Due, TaskCompletionSource Done)> _waiting = [];
    private DateTimeOffset _now = new(2026, 12, 3, 14, 0, 0, TimeSpan.Zero);

    public List<TimeSpan> Pauses { get; } = [];

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => _now;

    public override long GetTimestamp() => _now.UtcTicks;

    public Task Delay(TimeSpan time, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (time < TimeSpan.FromSeconds(1))
        {
            Pauses.Add(time);
            return Task.CompletedTask;
        }

        var done = new TaskCompletionSource();
        _waiting.Add((_now + time, done));
        cancellationToken.Register(() => done.TrySetCanceled(cancellationToken));
        return done.Task;
    }

    /// <param name="after">Lets what was woken up run, where it does not by itself.</param>
    public void Advance(TimeSpan time, Action? after = null)
    {
        var end = _now + time;
        while (true)
        {
            _waiting.RemoveAll(entry => entry.Done.Task.IsCompleted);
            var next = _waiting.Where(entry => entry.Due <= end).OrderBy(entry => entry.Due).FirstOrDefault();
            if (next.Done is null)
            {
                break;
            }

            _waiting.Remove(next);
            _now = next.Due;
            next.Done.TrySetResult();
            after?.Invoke();
        }

        _now = end;
    }
}

/// <summary>The widget's parts as it puts them together itself, on two made-up machines.</summary>
internal sealed class Setup
{
    public const string Mac = "aa:bb:cc:dd:ee:ff";

    public Setup(string? mac = Mac, Action<WakeMachineSettings>? configure = null, Action<FakeStore>? arrange = null, bool isSupported = true)
    {
        Machines = new MachineRegistry(Store, Store);
        Machines.Save(new SshMachine { Id = "tower", Name = "tower", Address = "tower.example.internal", User = "meerkat" });
        Machines.Save(new SshMachine { Id = "relay", Name = "pi", Address = "pi.example.internal", User = "meerkat" });
        var entry = new WakeMachineSettings { MachineId = "tower", MacAddress = mac };
        configure?.Invoke(entry);
        Store.Save("wol", new WakeSettings { Machines = [entry], ServerAddressesTaken = true });

        // Before the widget exists, which reads its settings as it is made.
        arrange?.Invoke(Store);
        Widget = new WakeOnLanWidget(Store, Store, Overlay, Overlay, Ssh, Machines, App, new Surroundings(
            Sender,
            Clock,
            Clock.Delay,
            LogPath: null,
            () => Neighbours,
            (_, _) => Task.FromResult(Resolved),
            Programs)
        { IsSupported = isSupported });
    }

    public FakeStore Store { get; } = new();

    public FakeApp App { get; } = new();

    public FakeSsh Ssh { get; } = new();

    public FakeSender Sender { get; } = new();

    public FakeOverlay Overlay { get; } = new();

    public FakePrograms Programs { get; } = new();

    public ManualClock Clock { get; } = new();

    public string Neighbours { get; set; } = string.Empty;

    public IPAddress[] Resolved { get; set; } = [];

    public MachineRegistry Machines { get; }

    public WakeOnLanWidget Widget { get; }

    public WakeService Service => Widget.Service;

    public WakeViewModel ViewModel => Widget.ViewModel;

    public PowerService Power => Widget.Power;

    public WakeMachineViewModel Tower => ViewModel.Machines.Single(machine => machine.Id == "tower");

    public IReadOnlyList<WakeLogEntry> Log => ViewModel.Entries;

    public WakeMachineSettings Stored(string id = "tower") =>
        Store.Load<WakeSettings>("wol").Machines.SingleOrDefault(entry => entry.MachineId == id) ?? new WakeMachineSettings { MachineId = id };

    public Setup Start()
    {
        // Without a context of its own, what a pause ends goes on right where the clock is moved.
        SynchronizationContext.SetSynchronizationContext(null);
        Widget.StartAsync(CancellationToken.None);
        return this;
    }
}
