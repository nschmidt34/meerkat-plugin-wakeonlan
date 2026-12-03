using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Plugins.WakeOnLan.Power;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.ViewModels;

/// <summary>A machine of the shared list in the settings of a group: whether it belongs to it, and where in the order.</summary>
public sealed partial class GroupMemberViewModel(GroupViewModel group, string id) : ObservableObject
{
    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private bool _isMember;

    [ObservableProperty]
    private bool _canMoveUp;

    [ObservableProperty]
    private bool _canMoveDown;

    public string Id { get; } = id;

    partial void OnIsMemberChanged(bool value) => group.SetMember(Id, value);

    [RelayCommand]
    private void MoveUp() => group.Move(Id, -1);

    [RelayCommand]
    private void MoveDown() => group.Move(Id, 1);
}

/// <summary>
/// One group: its card on the tab, with "Wake all" and "Shut down all", and its fields in the settings, which
/// are stored as soon as they are good.
/// </summary>
public sealed partial class GroupViewModel : ObservableObject
{
    // What Meerkat takes for itself unless told otherwise.
    private static readonly string[] MeerkatHotkeys = ["Ctrl+Alt+M", "Ctrl+Alt+H", "Ctrl+Alt+A"];

    private readonly WakeSettingsSource _settings;
    private readonly PowerService _power;
    private readonly ProgramService _programs;
    private readonly MachineRegistry _machines;

    // What the fields were last filled with, so that only what changed in the store replaces what is typed.
    private WakeGroupSettings? _shown;
    private bool _isFilling;

    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>The machines in their order.</summary>
    [ObservableProperty]
    private string _membersText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(WakeAllCommand))]
    private bool _canWake;

    /// <summary>What the last "Wake all" sent.</summary>
    [ObservableProperty]
    private bool _hasReport;

    [ObservableProperty]
    private string _reportText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    private string? _progressText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblems))]
    private string? _problemsText;

    /// <summary>Why "Wake all" did nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefusal))]
    private string? _refusal;

    [ObservableProperty]
    private string _nameText = string.Empty;

    [ObservableProperty]
    private string _wakeProgramText = string.Empty;

    [ObservableProperty]
    private string _wakeArgumentsText = string.Empty;

    [ObservableProperty]
    private string _shutdownProgramText = string.Empty;

    [ObservableProperty]
    private string _shutdownArgumentsText = string.Empty;

    [ObservableProperty]
    private string _checkProgramText = string.Empty;

    [ObservableProperty]
    private string _checkArgumentsText = string.Empty;

    [ObservableProperty]
    private string _wakeHotkeyText = string.Empty;

    [ObservableProperty]
    private string _shutdownHotkeyText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    /// <summary>Programs that are stored but cannot be run as things are.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    private string? _warning;

    [ObservableProperty]
    private bool _isRemoving;

    public GroupViewModel(string id, WakeSettingsSource settings, PowerService power, ProgramService programs, MachineRegistry machines)
    {
        Id = id;
        _settings = settings;
        _power = power;
        _programs = programs;
        _machines = machines;
        Shutdown = new ShutdownViewModel(power, programs, PowerTarget.Group(id));
        WakeRun = new ProgramRunViewModel(programs, PowerTarget.Group(id).WakeKey);
    }

    public string Id { get; }

    public ShutdownViewModel Shutdown { get; }

    public ProgramRunViewModel WakeRun { get; }

    public ObservableCollection<GroupMemberViewModel> Members { get; } = [];

    public bool HasProgress => ProgressText is not null;

    public bool HasProblems => ProblemsText is not null;

    public bool HasRefusal => Refusal is not null;

    public bool HasError => Error is not null;

    public bool HasWarning => Warning is not null;

    /// <summary>Fills in what is stored, where it differs from what was shown before.</summary>
    public void ShowSettings()
    {
        if (_settings.Group(Id) is not { } group)
        {
            return;
        }

        var before = _shown;
        _shown = group;
        _isFilling = true;
        Name = group.Name;
        if (before is null || before.Name != group.Name)
        {
            NameText = group.Name;
        }

        if (before is null || !Equals(before.WakeProgram, group.WakeProgram))
        {
            (WakeProgramText, WakeArgumentsText) = Fields(group.WakeProgram);
        }

        if (before is null || !Equals(before.ShutdownProgram, group.ShutdownProgram))
        {
            (ShutdownProgramText, ShutdownArgumentsText) = Fields(group.ShutdownProgram);
        }

        if (before is null || !Equals(before.CheckProgram, group.CheckProgram))
        {
            (CheckProgramText, CheckArgumentsText) = Fields(group.CheckProgram);
        }

        if (before is null || before.WakeHotkey != group.WakeHotkey)
        {
            WakeHotkeyText = group.WakeHotkey ?? string.Empty;
        }

        if (before is null || before.ShutdownHotkey != group.ShutdownHotkey)
        {
            ShutdownHotkeyText = group.ShutdownHotkey ?? string.Empty;
        }

        ShowMembers(group);
        _isFilling = false;

        var names = group.MachineIds.Select(id => _machines.Find(id)?.DisplayName ?? "a machine that is gone").ToList();
        MembersText = names.Count > 0 ? string.Join(" → ", names)
            : group.WakeProgram is { } wake ? $"Woken by {wake.Name()}"
            : "No machines chosen yet";
        CanWake = _power.CanWakeAll(group);
        var missing = new[] { group.WakeProgram, group.ShutdownProgram, group.CheckProgram }
            .OfType<ProgramCommand>()
            .Where(command => !_programs.CanRun(command.Program))
            .Select(command => command.Program)
            .Distinct()
            .ToList();
        Warning = missing.Count > 0 ? $"There is no program that can be run at {string.Join(" and ", missing)}." : null;
        Shutdown.Show();
        ShowState();
    }

    /// <summary>What is going on with it.</summary>
    public void ShowState()
    {
        var report = _power.WakeFor(Id);
        HasReport = report is not null && (_shown?.MachineIds.Count > 0 || report.Problems.Count > 0);
        ReportText = report?.Summary ?? string.Empty;
        ProgressText = report?.Progress;
        ProblemsText = report is { Problems.Count: > 0 } ? string.Join('\n', report.Problems) : null;
        WakeRun.Show();
        Shutdown.Show();

        // Why it could not be done goes once it can.
        if (Refusal is not null && _power.WakeRefusal(Id) is null)
        {
            Refusal = null;
        }
    }

    private bool CanWakeAll() => CanWake;

    [RelayCommand(CanExecute = nameof(CanWakeAll))]
    private async Task WakeAllAsync()
    {
        Refusal = _power.WakeRefusal(Id);
        if (Refusal is null)
        {
            Shutdown.Cancel();
            await _power.WakeAllAsync(Id);
        }
    }

    [RelayCommand]
    private void DismissWake()
    {
        Refusal = null;
        _power.DismissWake(Id);
    }

    [RelayCommand]
    private void AskToRemove() => IsRemoving = true;

    [RelayCommand]
    private void Keep() => IsRemoving = false;

    [RelayCommand]
    private void Remove()
    {
        Shutdown.Cancel();
        _settings.RemoveGroup(Id);
    }

    internal void SetMember(string machineId, bool isMember)
    {
        if (_isFilling || _settings.Group(Id) is not { } group || group.MachineIds.Contains(machineId) == isMember)
        {
            return;
        }

        if (isMember)
        {
            group.MachineIds.Add(machineId);
        }
        else
        {
            group.MachineIds.Remove(machineId);
        }

        _settings.SaveGroup(group);
    }

    internal void Move(string machineId, int direction)
    {
        if (_settings.Group(Id) is not { } group)
        {
            return;
        }

        // Among those that can be seen: a machine taken off the Machines page keeps its place unseen.
        var shown = group.MachineIds.Where(id => _machines.Find(id) is not null).ToList();
        var index = shown.IndexOf(machineId);
        if (index < 0 || index + direction < 0 || index + direction >= shown.Count)
        {
            return;
        }

        var here = group.MachineIds.IndexOf(machineId);
        var there = group.MachineIds.IndexOf(shown[index + direction]);
        (group.MachineIds[here], group.MachineIds[there]) = (group.MachineIds[there], group.MachineIds[here]);
        _settings.SaveGroup(group);
    }

    partial void OnNameTextChanged(string value) => Commit();

    partial void OnWakeProgramTextChanged(string value) => Commit();

    partial void OnWakeArgumentsTextChanged(string value) => Commit();

    partial void OnShutdownProgramTextChanged(string value) => Commit();

    partial void OnShutdownArgumentsTextChanged(string value) => Commit();

    partial void OnCheckProgramTextChanged(string value) => Commit();

    partial void OnCheckArgumentsTextChanged(string value) => Commit();

    partial void OnWakeHotkeyTextChanged(string value) => Commit();

    partial void OnShutdownHotkeyTextChanged(string value) => Commit();

    // The members first, in their order, then the other machines in the order of the shared list.
    private void ShowMembers(WakeGroupSettings group)
    {
        var chosen = group.MachineIds.Where(id => _machines.Find(id) is not null).ToList();
        List<string> order = [.. chosen, .. _machines.Machines.Select(machine => machine.Id).Where(id => !chosen.Contains(id))];
        for (var index = Members.Count - 1; index >= 0; index--)
        {
            if (!order.Contains(Members[index].Id))
            {
                Members.RemoveAt(index);
            }
        }

        for (var index = 0; index < order.Count; index++)
        {
            var member = Members.FirstOrDefault(candidate => candidate.Id == order[index]);
            if (member is null)
            {
                member = new GroupMemberViewModel(this, order[index]);
                Members.Insert(index, member);
            }
            else if (Members.IndexOf(member) != index)
            {
                Members.Move(Members.IndexOf(member), index);
            }

            var position = chosen.IndexOf(member.Id);
            var name = _machines.Find(member.Id)!.DisplayName;
            member.Title = position < 0 ? name : $"{position + 1}. {name}";
            member.IsMember = position >= 0;
            member.CanMoveUp = position > 0;
            member.CanMoveDown = position >= 0 && position < chosen.Count - 1;
        }
    }

    private void Commit()
    {
        if (_isFilling || _shown is null || _settings.Group(Id) is not { } group)
        {
            return;
        }

        Error = Validate(out var wakeHotkey, out var shutdownHotkey);
        if (Error is not null)
        {
            return;
        }

        var wake = ProgramCommand.Of(WakeProgramText, WakeArgumentsText);
        var shutdown = ProgramCommand.Of(ShutdownProgramText, ShutdownArgumentsText);
        var check = ProgramCommand.Of(CheckProgramText, CheckArgumentsText);
        var name = NameText.Trim();
        if (name == group.Name && Equals(wake, group.WakeProgram) && Equals(shutdown, group.ShutdownProgram)
            && Equals(check, group.CheckProgram) && wakeHotkey == group.WakeHotkey && shutdownHotkey == group.ShutdownHotkey)
        {
            return;
        }

        group.Name = name;
        group.WakeProgram = wake;
        group.ShutdownProgram = shutdown;
        group.CheckProgram = check;
        group.WakeHotkey = wakeHotkey;
        group.ShutdownHotkey = shutdownHotkey;
        _settings.SaveGroup(group);
    }

    private string? Validate(out string? wakeHotkey, out string? shutdownHotkey)
    {
        wakeHotkey = HotkeyText.Normalize(WakeHotkeyText);
        shutdownHotkey = HotkeyText.Normalize(ShutdownHotkeyText);

        if (string.IsNullOrWhiteSpace(NameText))
        {
            return "A group needs a name.";
        }

        foreach (var path in new[] { WakeProgramText, ShutdownProgramText, CheckProgramText })
        {
            if (!string.IsNullOrWhiteSpace(path) && !ProgramCommand.IsFullPath(path.Trim()))
            {
                return $"'{path.Trim()}' is not a full path such as /usr/local/bin/name or ~/.local/bin/name.";
            }
        }

        if ((!string.IsNullOrWhiteSpace(WakeHotkeyText) && wakeHotkey is null)
            || (!string.IsNullOrWhiteSpace(ShutdownHotkeyText) && shutdownHotkey is null))
        {
            return "A hotkey is Ctrl, Alt, Shift or Win and a letter, digit or F key, such as Ctrl+Alt+Shift+L.";
        }

        // Meerkat stores none of its settings while two hotkeys are the same.
        var mine = new[] { wakeHotkey, shutdownHotkey }.OfType<string>().ToList();
        if (mine.FirstOrDefault(MeerkatHotkeys.Contains) is { } taken)
        {
            return $"{taken} is a hotkey of Meerkat itself.";
        }

        var others = _settings.Groups.Where(group => group.Id != Id).SelectMany(group => new[] { group.WakeHotkey, group.ShutdownHotkey });
        return mine.Distinct().Count() != mine.Count || mine.Intersect(others.OfType<string>()).Any()
            ? "Every hotkey needs a combination of its own."
            : null;
    }

    private static (string Program, string Arguments) Fields(ProgramCommand? command) =>
        command is null ? (string.Empty, string.Empty) : (command.Program, string.Join('\n', command.Arguments));
}
