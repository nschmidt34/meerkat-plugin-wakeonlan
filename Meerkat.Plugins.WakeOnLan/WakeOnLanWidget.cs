using System.Net;
using Avalonia.Controls;
using Avalonia.Media;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Net;
using Meerkat.Plugins.WakeOnLan.Power;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.ViewModels;
using Meerkat.Plugins.WakeOnLan.Views;
using Meerkat.Plugins.WakeOnLan.Waking;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan;

/// <summary>
/// Wakes the machines of the shared list with Wake-on-LAN, alone or in groups, and shuts them down with a
/// program of the user on this computer. While it is enabled, widgets that show machines offer "Wake" for
/// those whose MAC address is known, and "Shut down" for those with such a program.
/// </summary>
public sealed class WakeOnLanWidget : IOverlayWidget
{
    public const string WidgetId = "wol";
    public const string WakeActionId = "wake";
    public const string ShutdownActionId = "shutdown";
    private const string NeedsLinuxOrWindows = "Wake-on-LAN works on Linux and Windows only: it starts programs and reads neighbours the way these two do. It does nothing here.";

    private readonly WakeSettingsSource _settings;
    private readonly ProgramService _programs;
    private readonly PowerService _power;
    private readonly IOverlayCommands _overlayCommands;
    private readonly IMeerkatApp _app;
    private readonly List<IDisposable> _offered = [];
    private readonly Dictionary<string, ProgramCommand> _asked = [];
    private readonly WakeService _service;
    private readonly WakeViewModel _viewModel;
    private readonly WakeSettingsPage _settingsPage;
    private readonly bool _isSupported;
    private Control? _view;
    private WakeHeaderView? _headerView;

    /// <summary>Meerkat creates the widget of a plugin with the services it offers; the rest is built here.</summary>
    public WakeOnLanWidget(
        IWidgetSettingsStore settingsStore,
        IWidgetSecretStore secretStore,
        IOverlayState overlayState,
        IOverlayCommands overlayCommands,
        ISshClient ssh,
        MachineRegistry machines,
        IMeerkatApp app)
        : this(settingsStore, secretStore, overlayState, overlayCommands, ssh, machines, app, Surroundings.System)
    {
    }

    internal WakeOnLanWidget(
        IWidgetSettingsStore settingsStore,
        IWidgetSecretStore secretStore,
        IOverlayState overlayState,
        IOverlayCommands overlayCommands,
        ISshClient ssh,
        MachineRegistry machines,
        IMeerkatApp app,
        Surroundings surroundings)
    {
        _isSupported = surroundings.IsSupported;
        var settings = new WakeSettingsSource(settingsStore, secretStore);
        _settings = settings;
        _overlayCommands = overlayCommands;
        _app = app;
        var log = new WakeLog(surroundings.LogPath, surroundings.Time);
        _service = new WakeService(settings, machines, ssh, surroundings.Sender, log, surroundings.Time, surroundings.Delay);
        var inspector = new MachineInspector(ssh, machines, surroundings.ReadNeighbours, surroundings.Resolve);
        _programs = new ProgramService(surroundings.Programs, log, surroundings.Time, surroundings.Delay);
        _power = new PowerService(settings, machines, _service, _programs);
        _viewModel = new WakeViewModel(settings, _service, _power, _programs, inspector, machines, log, overlayState, overlayCommands);
        _settingsPage = new WakeSettingsPage(_viewModel);

        // What is offered for the machines follows the settings and the list; the shell asks again when told.
        _service.Changed += OnChanged;
        _programs.Changed += OnChanged;
        settings.Changed += OnChanged;
        machines.Changed += OnChanged;
    }

    public event EventHandler? StatusChanged;

    public string Id => WidgetId;

    public string Title => "Wake-on-LAN";

    public string Icon => "";

    public Control View => _view ??= _isSupported
        ? new WakeWidgetView { DataContext = _viewModel }
        : new TextBlock { Text = NeedsLinuxOrWindows, TextWrapping = TextWrapping.Wrap };

    public Control HeaderView => _headerView ??= new WakeHeaderView { DataContext = _viewModel };

    Control? IOverlayWidget.HeaderView => _isSupported ? HeaderView : null;

#pragma warning disable CS0618 // Meerkat still shows such a page; moving to IOverlayWidget.Settings is open.
    public IWidgetSettingsPage SettingsPage => _settingsPage;

    IWidgetSettingsPage? IOverlayWidget.SettingsPage => _isSupported ? SettingsPage : null;
#pragma warning restore CS0618

    /// <summary>Only while a program runs or a machine is being waited for.</summary>
    public WidgetStatus? Status
    {
        get
        {
            if (!_isSupported)
            {
                return new WidgetStatus("Wake", "needs Linux or Windows", WidgetSeverity.Warning);
            }

            var running = _programs.Runs
                .Where(run => run.State == ProgramRunState.Running)
                .OrderBy(run => run.Purpose == ProgramPurpose.ShutDown ? 0 : 1)
                .FirstOrDefault();
            if (running is not null)
            {
                return new WidgetStatus(
                    running.Purpose == ProgramPurpose.ShutDown ? "Shut down" : "Wake",
                    $"{running.Subject} {WakeJob.Duration(running.Elapsed)}",
                    WidgetSeverity.Ok);
            }

            var waiting = _service.Jobs.Where(job => job.State == WakeJobState.Waiting).ToList();
            return waiting.Count switch
            {
                0 => null,
                1 => new WidgetStatus("Wake", $"{waiting[0].MachineName} {WakeJob.Duration(waiting[0].Elapsed)}", WidgetSeverity.Ok),
                _ => new WidgetStatus("Wake", $"{waiting.Count} waiting", WidgetSeverity.Ok),
            };
        }
    }

    public IReadOnlyList<WidgetAlert> Alerts => [.. _service.Alerts, .. _programs.Alerts(_power.IsThere)];

    /// <summary>
    /// The global hotkeys set up for groups. Meerkat reads them once, as it makes the widget: a change shows
    /// after a restart.
    /// </summary>
    public IReadOnlyList<WidgetHotkey> Hotkeys
    {
        get
        {
            var hotkeys = new List<WidgetHotkey>();
            if (!_isSupported)
            {
                return hotkeys;
            }

            foreach (var group in _settings.Groups)
            {
                var id = group.Id;
                if (group.WakeHotkey is { } wake)
                {
                    hotkeys.Add(new WidgetHotkey($"wake-{id}", $"Wake all of {group.Name}", wake, () => WakeByHotkey(id)));
                }

                if (group.ShutdownHotkey is { } shutdown)
                {
                    hotkeys.Add(new WidgetHotkey($"shutdown-{id}", $"Shut down all of {group.Name} (asks first)", shutdown, () => AskOnTab(id)));
                }
            }

            return hotkeys;
        }
    }

    /// <summary>"Wake all" and "Shut down all" of each group, for the action search.</summary>
    public IReadOnlyList<WidgetAction> Actions
    {
        get
        {
            var actions = new List<WidgetAction>();
            if (!_service.IsEnabled)
            {
                return actions;
            }

            foreach (var group in _settings.Groups)
            {
                var id = group.Id;
                // What is not possible right now is left out.
                if (_power.CanWakeAll(group) && _power.WakeRefusal(id) is null)
                {
                    actions.Add(new WidgetAction
                    {
                        Id = $"wake-{id}",
                        Title = $"Wake all of {group.Name}",
                        Hint = group.MachineIds.Count switch { 0 => null, 1 => "1 machine", var count => $"{count} machines" },
                        Run = (_, cancellationToken) => _power.WakeAllAsync(id).WaitAsync(cancellationToken),
                    });
                }

                var target = PowerTarget.Group(id);
                if (!_programs.IsRunning(target.ShutdownKey) && _power.PlanFor(target) is { } plan)
                {
                    actions.Add(ShutdownAction(id, plan));
                }
            }

            return actions;
        }
    }

    internal WakeViewModel ViewModel => _viewModel;

    internal WakeService Service => _service;

    internal PowerService Power => _power;

    internal ProgramService Programs => _programs;

    // Added while the widget runs, taken back when it stops: a widget that is switched off offers nothing.
    // Wake is offered whether the machine answers or not: one that is taken for off may only be slow, and the
    // widget showing it decides where a button for it helps.
    private void OfferMachineActions()
    {
        WithdrawMachineActions();
        var actions = _app.Machines.Actions;
        _offered.Add(actions.Add(new MachineAction
        {
            Id = WakeActionId,
            Label = "Wake",
            SearchLabel = "Wake server",
            ShowOnOfflineCard = true,
            AppliesTo = machine => _service.IsEnabled && _service.CanWake(machine.Id),
            Run = (machine, _, cancellationToken) => _service.WakeAsync(machine.Id, cancellationToken),
        }));

        _offered.Add(actions.Add(new MachineAction
        {
            Id = ShutdownActionId,
            Label = "Shut down …",
            SearchLabel = "Shut down server",
            AppliesTo = machine => _service.IsEnabled
                && machine.IsOnline
                && !_programs.IsRunning(PowerTarget.Machine(machine.Id).ShutdownKey)
                && _power.PlanFor(PowerTarget.Machine(machine.Id)) is not null,
            Confirm = (machine, _) => AskToShutDown(machine),
            RunningText = (machine, _) => _power.PlanFor(PowerTarget.Machine(machine.Id)) is { } plan ? $"{plan.Program.Name()} is running …" : "Shutting down …",
            Run = (machine, _, cancellationToken) => ShutDownAsync(machine, cancellationToken),
        }));
    }

    private void WithdrawMachineActions()
    {
        _offered.ForEach(offered => offered.Dispose());
        _offered.Clear();
        _asked.Clear();
    }

    // The command the user is shown is the one that is run: a program that was changed while the question
    // was open is refused by the power service.
    private WidgetActionConfirmation? AskToShutDown(WidgetMachine machine)
    {
        if (_power.PlanFor(PowerTarget.Machine(machine.Id)) is not { } plan)
        {
            _asked.Remove(machine.Id);
            return null;
        }

        _asked[machine.Id] = plan.Program;
        return plan.Confirmation(isGroup: false);
    }

    // Without a question before it nothing is run: there would be no command the user was shown.
    private Task<WidgetActionResult> ShutDownAsync(WidgetMachine machine, CancellationToken cancellationToken) =>
        _asked.Remove(machine.Id, out var shown)
            ? _power.ShutDownAsync(PowerTarget.Machine(machine.Id), shown, cancellationToken)
            : Task.FromResult(WidgetActionResult.Failure("Nothing was run: the shutdown program was not shown first."));

    // With a check, the question has to show what it wrote, which takes a while: it is asked on the tab. Without
    // one the action search asks itself and follows the program to its end.
    private WidgetAction ShutdownAction(string groupId, ShutdownPlan plan)
    {
        var confirmation = plan.Confirmation(isGroup: true);
        return new WidgetAction
        {
            Id = $"shutdown-{groupId}",
            Title = $"Shut down all of {plan.Name}",
            Hint = plan.Check is null ? null : "checks first",
            Confirm = plan.Check is null ? _ => confirmation : null,
            Run = plan.Check is null
                ? (_, cancellationToken) => _power.ShutDownAsync(PowerTarget.Group(groupId), plan.Program, cancellationToken)
                : (_, _) =>
                {
                    AskOnTab(groupId);
                    return Task.FromResult(WidgetActionResult.Done);
                },
        };
    }

    private void WakeByHotkey(string groupId)
    {
        _overlayCommands.ShowWidget(WidgetId);
        _viewModel.Groups.FirstOrDefault(group => group.Id == groupId)?.WakeAllCommand.Execute(null);
    }

    // Opens the tab first: a question is withdrawn when the panel closes.
    private void AskOnTab(string groupId)
    {
        _overlayCommands.ShowWidget(WidgetId);
        _viewModel.Groups.FirstOrDefault(group => group.Id == groupId)?.Shutdown.Ask();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Elsewhere the widget stays off: nothing is offered for a machine, and nothing is read or sent.
        if (!_isSupported)
        {
            OnChanged(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        _service.IsEnabled = true;
        OfferMachineActions();
        _viewModel.Start();
        OnChanged(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        // A program that runs is left to finish: ending a shutdown halfway would be worse than not seeing it.
        _viewModel.Stop();
        WithdrawMachineActions();
        _service.IsEnabled = false;
        _service.StopAll();
        OnChanged(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    private void OnChanged(object? sender, EventArgs e) => StatusChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>What of the world around the widget its tests replace.</summary>
internal sealed record Surroundings(
    IPacketSender Sender,
    TimeProvider Time,
    Func<TimeSpan, CancellationToken, Task> Delay,
    string? LogPath,
    Func<string> ReadNeighbours,
    Func<string, CancellationToken, Task<IPAddress[]>> Resolve,
    IProgramRunner Programs)
{
    /// <summary>Whether this is the system the widget is written for.</summary>
    public bool IsSupported { get; init; } = OperatingSystem.IsLinux() || OperatingSystem.IsWindows();

    public static Surroundings System => new(
        new UdpPacketSender(),
        TimeProvider.System,
        Task.Delay,
        WakeLog.DefaultPath,
        MachineInspector.ReadSystemNeighbours,
        Dns.GetHostAddressesAsync,
        new ProgramRunner());
}
