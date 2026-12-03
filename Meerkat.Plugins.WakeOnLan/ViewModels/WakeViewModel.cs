using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Power;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.Waking;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.ViewModels;

/// <summary>
/// The groups and the machines of the shared list as the tab and the settings show them, and the log. Machines are only
/// reached when the user asks, and once for a MAC address that is missing while the tab is shown.
/// </summary>
public sealed partial class WakeViewModel : ObservableObject
{
    private readonly WakeSettingsSource _settings;
    private readonly WakeService _service;
    private readonly PowerService _power;
    private readonly ProgramService _programs;
    private readonly MachineInspector _inspector;
    private readonly MachineRegistry _machines;
    private readonly WakeLog _log;
    private readonly IOverlayState _overlayState;
    private readonly IOverlayCommands _overlayCommands;

    // A machine is asked on its own once only, however often the tab is opened.
    private readonly HashSet<string> _asked = [];

    private bool _isRunning;
    private bool _isAttached;
    private bool _wasPanelOpen;
    private CancellationTokenSource _reading = new();

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLog))]
    private IReadOnlyList<WakeLogEntry> _entries = [];

    [ObservableProperty]
    private bool _hasGroups;

    /// <summary>The name of a group that is about to be added.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGroupCommand))]
    private string _newGroupName = string.Empty;

    public WakeViewModel(
        WakeSettingsSource settings,
        WakeService service,
        PowerService power,
        ProgramService programs,
        MachineInspector inspector,
        MachineRegistry machines,
        WakeLog log,
        IOverlayState overlayState,
        IOverlayCommands overlayCommands)
    {
        _settings = settings;
        _service = service;
        _power = power;
        _programs = programs;
        _inspector = inspector;
        _machines = machines;
        _log = log;
        _overlayState = overlayState;
        _overlayCommands = overlayCommands;

        machines.Changed += (_, _) => LoadMachines();
        settings.Changed += (_, _) =>
        {
            LoadGroups();
            ShowSettings();
        };
        service.Changed += (_, _) => ShowJobs();
        power.Changed += (_, _) => ShowRuns();
        programs.Changed += (_, _) => ShowRuns();
        log.Changed += (_, _) => ShowLog();
        overlayState.Changed += (_, _) => OnOverlayChanged();
        _wasPanelOpen = overlayState.IsPanelOpen;
        LoadMachines();
        ShowLog();
    }

    public ObservableCollection<WakeMachineViewModel> Machines { get; } = [];

    public ObservableCollection<GroupViewModel> Groups { get; } = [];

    public bool HasLog => Entries.Count > 0;

    /// <summary>The reading of missing addresses that runs right now.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        if (_isRunning)
        {
            return;
        }

        _isRunning = true;
        _reading = new CancellationTokenSource();
        ReadMissing();
    }

    public void Stop()
    {
        if (!_isRunning)
        {
            return;
        }

        _isRunning = false;
        _reading.Cancel();
        WithdrawQuestions();
    }

    /// <summary>Told by the view: whether it is part of the panel, which it is while its tab is chosen.</summary>
    public void SetAttached(bool isAttached)
    {
        _isAttached = isAttached;
        ReadMissing();
    }

    [RelayCommand]
    private void OpenSettings() => _overlayCommands.OpenSettings();

    [RelayCommand]
    private void OpenMachines() => _overlayCommands.OpenMachines();

    private bool CanAddGroup() => !string.IsNullOrWhiteSpace(NewGroupName);

    [RelayCommand(CanExecute = nameof(CanAddGroup))]
    private void AddGroup()
    {
        if (!CanAddGroup())
        {
            return;
        }

        var group = new WakeGroupSettings { Id = Guid.NewGuid().ToString("N")[..12], Name = NewGroupName.Trim() };
        NewGroupName = string.Empty;
        _settings.SaveGroup(group);
    }

    // A question nobody sees any more must not be answered by a click later on.
    private void OnOverlayChanged()
    {
        if (_wasPanelOpen && !_overlayState.IsPanelOpen)
        {
            WithdrawQuestions();
        }

        _wasPanelOpen = _overlayState.IsPanelOpen;
        ReadMissing();
    }

    private void WithdrawQuestions()
    {
        foreach (var shutdown in Groups.Select(group => group.Shutdown).Concat(Machines.Select(machine => machine.Shutdown)))
        {
            shutdown.Cancel();
        }
    }

    // Kept by id, like the machines.
    private void LoadGroups()
    {
        var groups = _settings.Groups;
        for (var index = Groups.Count - 1; index >= 0; index--)
        {
            if (groups.All(group => group.Id != Groups[index].Id))
            {
                Groups[index].Shutdown.Cancel();
                Groups.RemoveAt(index);
            }
        }

        for (var index = 0; index < groups.Count; index++)
        {
            var shown = Groups.FirstOrDefault(candidate => candidate.Id == groups[index].Id);
            if (shown is null)
            {
                Groups.Insert(index, new GroupViewModel(groups[index].Id, _settings, _power, _programs, _machines));
            }
        }

        HasGroups = Groups.Count > 0;
    }

    private void ShowRuns()
    {
        foreach (var group in Groups)
        {
            group.ShowState();
        }

        foreach (var machine in Machines)
        {
            machine.Shutdown.Show();
        }
    }

    private void ReadMissing()
    {
        if (!_isRunning || !_isAttached || !_overlayState.IsVisible || !_overlayState.IsPanelOpen)
        {
            return;
        }

        var missing = Machines.Where(machine => !machine.HasMac && _asked.Add(machine.Id)).ToList();
        if (missing.Count > 0)
        {
            Reading = Task.WhenAll([Reading, .. missing.Select(machine => machine.ReadAutomaticallyAsync(_reading.Token))]);
        }
    }

    // Kept by id, so that what is open or being typed stays when the list changes.
    private void LoadMachines()
    {
        var machines = _machines.Machines;
        for (var index = Machines.Count - 1; index >= 0; index--)
        {
            if (machines.All(machine => machine.Id != Machines[index].Id))
            {
                Machines.RemoveAt(index);
            }
        }

        for (var index = 0; index < machines.Count; index++)
        {
            var machine = machines[index];
            var shown = Machines.FirstOrDefault(candidate => candidate.Id == machine.Id);
            if (shown is null)
            {
                Machines.Insert(index, new WakeMachineViewModel(
                    machine.Id, _settings, _service, _inspector, _machines, new ShutdownViewModel(_power, _programs, PowerTarget.Machine(machine.Id))));
            }
            else if (Machines.IndexOf(shown) != index)
            {
                Machines.Move(Machines.IndexOf(shown), index);
            }
        }

        foreach (var machine in Machines)
        {
            machine.ShowMachine();
        }

        IsEmpty = Machines.Count == 0;
        LoadGroups();
        ShowSettings();
        ShowJobs();
        ReadMissing();
    }

    private void ShowSettings()
    {
        foreach (var machine in Machines)
        {
            machine.ShowSettings();
        }

        foreach (var group in Groups)
        {
            group.ShowSettings();
        }

        var setUp = Machines.Count(machine => machine.HasMac);
        Summary = Machines.Count == 0 ? "no machines" : $"{setUp} of {Machines.Count} set up";
    }

    private void ShowJobs()
    {
        foreach (var machine in Machines)
        {
            machine.ShowJob(_service.JobFor(machine.Id));
        }

        foreach (var group in Groups)
        {
            group.ShowState();
        }
    }

    private void ShowLog() => Entries = [.. _log.Entries.Take(20)];
}
