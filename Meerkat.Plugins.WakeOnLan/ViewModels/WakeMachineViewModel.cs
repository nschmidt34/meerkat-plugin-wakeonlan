using System.Globalization;
using System.Net.NetworkInformation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Meerkat.Plugins.WakeOnLan.Net;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.Waking;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.ViewModels;

/// <summary>Where the packet for a machine is sent from.</summary>
public sealed record RelayChoice(string? Id, string Title);

/// <summary>
/// One machine: its settings, which are stored as soon as all of them are good, and what is going on with
/// it. There is no save button.
/// </summary>
public sealed partial class WakeMachineViewModel(
    string id,
    WakeSettingsSource settings,
    WakeService service,
    MachineInspector inspector,
    MachineRegistry machines,
    ShutdownViewModel shutdown) : ObservableObject
{
    private static readonly RelayChoice Direct = new(null, "This computer");

    // What the fields were last filled with, so that only what changed in the store replaces what is typed.
    private WakeMachineSettings? _shown;
    private bool _isFilling;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _destination = string.Empty;

    [ObservableProperty]
    private string _macText = string.Empty;

    [ObservableProperty]
    private string _broadcastText = string.Empty;

    [ObservableProperty]
    private string _portText = string.Empty;

    [ObservableProperty]
    private string _packetsText = string.Empty;

    [ObservableProperty]
    private string _intervalText = string.Empty;

    [ObservableProperty]
    private string _waitText = string.Empty;

    [ObservableProperty]
    private string _shutdownProgramText = string.Empty;

    [ObservableProperty]
    private string _shutdownArgumentsText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<RelayChoice> _relays = [Direct];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RelayWarning))]
    private RelayChoice? _relay = Direct;

    /// <summary>Only ever what is being typed; a stored password is never put back into it.</summary>
    [ObservableProperty]
    private string _passwordText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordPlaceholder))]
    [NotifyPropertyChangedFor(nameof(RelayWarning))]
    private bool _hasPassword;

    /// <summary>Why what is typed is not stored.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    /// <summary>The address of the network card as stored, for the head of the card.</summary>
    [ObservableProperty]
    private string _addressText = string.Empty;

    [ObservableProperty]
    private bool _hasMac;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMacHint))]
    private string? _macHint;

    /// <summary>What the last reading, check, test or attempt to wake had to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string? _note;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoteDetails))]
    private string? _noteDetails;

    [ObservableProperty]
    private bool _isNoteFailure;

    /// <summary>An address the machine reported that differs from the one entered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestion))]
    [NotifyPropertyChangedFor(nameof(SuggestionText))]
    private string? _suggestedMac;

    private MacSource _suggestedSource;

    [ObservableProperty]
    private bool _isWaiting;

    [ObservableProperty]
    private double _progress;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutcome))]
    private string? _outcome;

    [ObservableProperty]
    private bool _isOutcomeFailure;

    public string Id { get; } = id;

    /// <summary>Shutting the machine down with the program set up for it.</summary>
    public ShutdownViewModel Shutdown { get; } = shutdown;

    public bool HasError => Error is not null;

    public bool HasMacHint => MacHint is not null;

    public bool HasNote => Note is not null;

    public bool HasNoteDetails => NoteDetails is not null;

    public bool HasSuggestion => SuggestedMac is not null;

    public string? SuggestionText => SuggestedMac is null ? null : $"Use {SuggestedMac}";

    public bool HasOutcome => Outcome is not null;

    public string PasswordPlaceholder => HasPassword ? "stored; type to replace" : "none";

    public string? RelayWarning => HasPassword && Relay?.Id is not null
        ? "A SecureOn password is not sent through a relay, as it would show there in the process list."
        : null;

    private SshMachine? Machine => machines.Find(Id);

    /// <summary>Name, connection and the other machines that could relay.</summary>
    public void ShowMachine()
    {
        if (Machine is not { } machine)
        {
            return;
        }

        Name = machine.DisplayName;
        Destination = machine.Destination;
        _isFilling = true;
        var chosen = _shown?.RelayMachineId;
        Relays =
        [
            Direct,
            .. machines.Machines.Where(other => other.Id != Id).Select(other => new RelayChoice(other.Id, other.DisplayName)),
        ];
        Relay = ChoiceFor(chosen);
        _isFilling = false;
    }

    /// <summary>Fills in what is stored, where it differs from what was shown before.</summary>
    public void ShowSettings()
    {
        var entry = settings.For(Id);
        var before = _shown;
        _shown = entry;
        _isFilling = true;
        if (before is null || before.MacAddress != entry.MacAddress)
        {
            MacText = entry.MacAddress ?? string.Empty;
        }

        if (before is null || before.BroadcastAddress != entry.BroadcastAddress)
        {
            BroadcastText = entry.BroadcastAddress ?? string.Empty;
        }

        if (before is null || before.Port != entry.Port)
        {
            PortText = Number(entry.Port);
        }

        if (before is null || before.Packets != entry.Packets)
        {
            PacketsText = Number(entry.Packets);
        }

        if (before is null || before.IntervalMilliseconds != entry.IntervalMilliseconds)
        {
            IntervalText = Number(entry.IntervalMilliseconds);
        }

        if (before is null || before.WaitSeconds != entry.WaitSeconds)
        {
            WaitText = Number(entry.WaitSeconds);
        }

        if (before is null || before.RelayMachineId != entry.RelayMachineId)
        {
            Relay = ChoiceFor(entry.RelayMachineId);
        }

        if (before is null || !Equals(before.ShutdownProgram, entry.ShutdownProgram))
        {
            ShutdownProgramText = entry.ShutdownProgram?.Program ?? string.Empty;
            ShutdownArgumentsText = string.Join('\n', entry.ShutdownProgram?.Arguments ?? []);
        }

        _isFilling = false;
        Shutdown.Show();
        HasPassword = entry.HasPassword;
        HasMac = MagicPacket.TryParseMacAddress(entry.MacAddress, out var mac);
        AddressText = HasMac ? MagicPacket.Format(mac)
            : string.IsNullOrWhiteSpace(entry.MacAddress) ? "No MAC address yet"
            : $"'{entry.MacAddress}' is not a MAC address";
        MacHint = !HasMac ? null : entry.MacFrom switch
        {
            MacSource.Machine => "Read from the machine.",
            MacSource.Neighbours => "Found in the neighbour table of this computer.",
            MacSource.Server => "Taken over from the settings of the Server widget.",
            _ => null,
        };
    }

    public void ShowJob(WakeJob? job)
    {
        IsWaiting = job?.State == WakeJobState.Waiting;
        Progress = job is null || job.Limit <= TimeSpan.Zero ? 0 : Math.Min(100, 100 * (job.Elapsed / job.Limit));
        ProgressText = job is null ? string.Empty
            : $"Waiting for {job.MachineName} to answer … {WakeJob.Duration(job.Elapsed)} of {WakeJob.Duration(job.Limit)}";
        Outcome = job?.State switch
        {
            WakeJobState.Up => $"{job.MachineName} answered {WakeJob.Duration(job.Elapsed)} after the packet.",
            WakeJobState.TimedOut => $"{job.MachineName} did not answer within {WakeJob.Duration(job.Limit)}.",
            WakeJobState.Stopped => "Stopped waiting.",
            _ => null,
        };
        IsOutcomeFailure = job?.State == WakeJobState.TimedOut;
    }

    /// <summary>Fills in a MAC address that is missing; says nothing where there is none to be had.</summary>
    public async Task ReadAutomaticallyAsync(CancellationToken cancellationToken)
    {
        if (Machine is not { } machine)
        {
            return;
        }

        try
        {
            var reading = await inspector.ReadMacAsync(machine, cancellationToken);

            // Whatever was typed in the meantime stays.
            if (reading.Address is { } address && string.IsNullOrWhiteSpace(settings.For(Id).MacAddress))
            {
                Store(MagicPacket.Format(address), reading.Source);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        if (Machine is not { } machine)
        {
            return;
        }

        Say("Reading the MAC address …");
        var reading = await inspector.ReadMacAsync(machine, cancellationToken);
        if (reading.Address is not { } address)
        {
            Say(reading.Text, isFailure: true);
            return;
        }

        var found = MagicPacket.Format(address);
        var entry = settings.For(Id);
        if (string.IsNullOrWhiteSpace(entry.MacAddress))
        {
            Store(found, reading.Source);
            Say($"{found}. {reading.Text}");
        }
        else if (MagicPacket.TryParseMacAddress(entry.MacAddress, out var entered) && entered.Equals(address))
        {
            Say($"{reading.Text} It is the address entered.");
        }
        else
        {
            // Never replaced unasked: the card to wake may be another than the one in use.
            Say($"{reading.Text} It says {found}, but {entry.MacAddress} is entered.");
            _suggestedSource = reading.Source;
            SuggestedMac = found;
        }
    }

    [RelayCommand]
    private void UseSuggested()
    {
        if (SuggestedMac is { } mac)
        {
            Store(mac, _suggestedSource);
            Say($"{mac} is entered now.");
        }
    }

    [RelayCommand]
    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (Machine is not { } machine)
        {
            return;
        }

        Say($"Asking {machine.DisplayName} …");
        var check = await inspector.CheckAsync(machine, cancellationToken);
        Say(check.Text, check.Details, check.Verdict is WakeVerdict.Disabled or WakeVerdict.Unsupported);
    }

    [RelayCommand]
    private async Task SendTestAsync(CancellationToken cancellationToken)
    {
        Say("Sending …");
        var result = await service.SendTestAsync(Id, cancellationToken);
        Say(result.Message, result.Detail, !result.Succeeded);
    }

    [RelayCommand]
    private async Task WakeAsync(CancellationToken cancellationToken)
    {
        DismissNote();
        var result = await service.WakeAsync(Id, cancellationToken);

        // While waiting, the progress says all there is to say.
        if (!result.Succeeded || service.JobFor(Id) is null)
        {
            Say(result.Message, result.Detail, !result.Succeeded);
        }
    }

    [RelayCommand]
    private void StopWaiting() => service.StopWaiting(Id);

    [RelayCommand]
    private void DismissOutcome() => service.Dismiss(Id);

    [RelayCommand]
    private void DismissNote()
    {
        Note = null;
        NoteDetails = null;
        SuggestedMac = null;
        IsNoteFailure = false;
    }

    [RelayCommand]
    private void RemovePassword() => StorePassword(null);

    partial void OnMacTextChanged(string value) => Commit();

    partial void OnBroadcastTextChanged(string value) => Commit();

    partial void OnPortTextChanged(string value) => Commit();

    partial void OnPacketsTextChanged(string value) => Commit();

    partial void OnIntervalTextChanged(string value) => Commit();

    partial void OnWaitTextChanged(string value) => Commit();

    partial void OnRelayChanged(RelayChoice? value) => Commit();

    partial void OnShutdownProgramTextChanged(string value) => Commit();

    partial void OnShutdownArgumentsTextChanged(string value) => Commit();

    partial void OnPasswordTextChanged(string value)
    {
        if (_isFilling || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!MagicPacket.TryParsePassword(value, out _))
        {
            // What was typed is not repeated: it may be nearly the password.
            Error = "A SecureOn password is six bytes such as aa:bb:cc:dd:ee:ff, or four such as 192.168.0.1.";
            return;
        }

        StorePassword(value);
    }

    private void StorePassword(string? password)
    {
        try
        {
            settings.SetPassword(Id, password);
            Error = null;
            _isFilling = true;
            PasswordText = string.Empty;
            _isFilling = false;
            Say(password is null ? "The SecureOn password is forgotten." : "The SecureOn password is in the secret store.");
        }
        catch (Exception exception)
        {
            Say("The secret store did not take the change.", exception.Message, isFailure: true);
        }
    }

    // A ComboBox may report no choice for a moment while its list is replaced; the stored one stays then.
    private void Commit()
    {
        if (_isFilling || _shown is null)
        {
            return;
        }

        Error = Validate(out var port, out var packets, out var interval, out var wait);
        if (Error is not null)
        {
            return;
        }

        var entry = settings.For(Id);
        var before = entry.Clone();
        var mac = Optional(MacText);
        if (mac != Optional(entry.MacAddress ?? string.Empty))
        {
            entry.MacAddress = mac;
            entry.MacFrom = MacSource.Entered;
        }

        entry.BroadcastAddress = Optional(BroadcastText);
        entry.Port = port;
        entry.Packets = packets;
        entry.IntervalMilliseconds = interval;
        entry.WaitSeconds = wait;
        entry.ShutdownProgram = ProgramCommand.Of(ShutdownProgramText, ShutdownArgumentsText);
        if (Relay is { } relay)
        {
            entry.RelayMachineId = relay.Id;
        }

        if ((entry.MacAddress, entry.BroadcastAddress, entry.Port, entry.Packets, entry.IntervalMilliseconds, entry.WaitSeconds, entry.RelayMachineId)
            != (before.MacAddress, before.BroadcastAddress, before.Port, before.Packets, before.IntervalMilliseconds, before.WaitSeconds, before.RelayMachineId)
            || !Equals(entry.ShutdownProgram, before.ShutdownProgram))
        {
            settings.Save(entry);
        }
    }

    private string? Validate(out int port, out int packets, out int interval, out int wait)
    {
        var valid = TryNumber(PortText, 1, 65535, WakeMachineSettings.DefaultPort, out port);
        var validPackets = TryNumber(PacketsText, 1, Limits.MaximumPackets, WakeMachineSettings.DefaultPackets, out packets);
        var validInterval = TryNumber(IntervalText, 0, Limits.MaximumIntervalMilliseconds, WakeMachineSettings.DefaultIntervalMilliseconds, out interval);
        var validWait = TryNumber(WaitText, 0, Limits.MaximumWaitSeconds, WakeMachineSettings.DefaultWaitSeconds, out wait);

        if (Optional(MacText) is { } mac && !MagicPacket.TryParseMacAddress(mac, out _))
        {
            return $"'{mac}' is not a MAC address such as aa:bb:cc:dd:ee:ff.";
        }

        if (!MagicPacket.TryParseBroadcastAddress(BroadcastText, out _))
        {
            return $"'{BroadcastText.Trim()}' is not a broadcast address such as 192.168.1.255.";
        }

        if (!string.IsNullOrWhiteSpace(ShutdownProgramText) && !ProgramCommand.IsFullPath(ShutdownProgramText.Trim()))
        {
            return $"'{ShutdownProgramText.Trim()}' is not a full path such as /usr/local/bin/name or ~/.local/bin/name.";
        }

        return !valid ? "The port is a number from 1 to 65535."
            : !validPackets ? $"Packets are a number from 1 to {Limits.MaximumPackets}."
            : !validInterval ? $"The pause between packets is 0 to {Limits.MaximumIntervalMilliseconds} milliseconds."
            : !validWait ? $"The wait is 0 to {Limits.MaximumWaitSeconds} seconds."
            : null;
    }

    private void Store(string mac, MacSource source)
    {
        var entry = settings.For(Id);
        entry.MacAddress = mac;
        entry.MacFrom = source;
        settings.Save(entry);
        SuggestedMac = null;
    }

    private void Say(string? note, string? details = null, bool isFailure = false)
    {
        SuggestedMac = null;
        NoteDetails = details;
        IsNoteFailure = isFailure;
        Note = note;
    }

    private RelayChoice ChoiceFor(string? machineId)
    {
        if (string.IsNullOrEmpty(machineId))
        {
            return Direct;
        }

        if (Relays.FirstOrDefault(choice => choice.Id == machineId) is { } known)
        {
            return known;
        }

        var gone = new RelayChoice(machineId, "A machine that is no longer there");
        Relays = [.. Relays, gone];
        return gone;
    }

    // An emptied field stands for the default.
    private static bool TryNumber(string text, int minimum, int maximum, int fallback, out int value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = fallback;
            return true;
        }

        return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= minimum && value <= maximum;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string? Optional(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
