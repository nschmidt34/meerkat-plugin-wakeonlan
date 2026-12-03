using System.Text.Json.Serialization;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Net;
using Meerkat.Plugins.WakeOnLan.Programs;

namespace Meerkat.Plugins.WakeOnLan.Settings;

/// <summary>Where the MAC address of a machine came from.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MacSource>))]
public enum MacSource
{
    /// <summary>Typed in; never replaced without being asked.</summary>
    Entered,

    /// <summary>Read from the machine over SSH.</summary>
    Machine,

    /// <summary>Found in the neighbour table of this computer.</summary>
    Neighbours,

    /// <summary>Copied from an address field in the settings section of the Server widget.</summary>
    Server,
}

/// <summary>How one machine of the shared list is woken.</summary>
public sealed class WakeMachineSettings
{
    public const int DefaultPort = 9;
    public const int DefaultPackets = 3;
    public const int DefaultIntervalMilliseconds = 100;
    public const int DefaultWaitSeconds = 120;

    public string MachineId { get; set; } = string.Empty;

    /// <summary>The one thing that has to be known.</summary>
    public string? MacAddress { get; set; }

    public MacSource MacFrom { get; set; }

    /// <summary>Null means 255.255.255.255.</summary>
    public string? BroadcastAddress { get; set; }

    public int Port { get; set; } = DefaultPort;

    public int Packets { get; set; } = DefaultPackets;

    public int IntervalMilliseconds { get; set; } = DefaultIntervalMilliseconds;

    /// <summary>How long to wait for the machine to answer; 0 does not wait.</summary>
    public int WaitSeconds { get; set; } = DefaultWaitSeconds;

    /// <summary>The machine of the shared list that sends the packet; null sends from this computer.</summary>
    public string? RelayMachineId { get; set; }

    /// <summary>Whether a SecureOn password is kept in the secret store. The password itself is never here.</summary>
    public bool HasPassword { get; set; }

    /// <summary>What "Shut down" of this machine runs on this computer; without one it is not offered.</summary>
    public ProgramCommand? ShutdownProgram { get; set; }

    public WakeMachineSettings Clone() => (WakeMachineSettings)MemberwiseClone();

    // A settings file written by hand may say anything.
    internal void Bound()
    {
        Port = Port is >= 1 and <= 65535 ? Port : DefaultPort;
        Packets = Math.Clamp(Packets, 1, Limits.MaximumPackets);
        IntervalMilliseconds = Math.Clamp(IntervalMilliseconds, 0, Limits.MaximumIntervalMilliseconds);
        WaitSeconds = Math.Clamp(WaitSeconds, 0, Limits.MaximumWaitSeconds);
        ShutdownProgram = ProgramCommand.Bound(ShutdownProgram);
    }
}

public sealed class WakeSettings
{
    public List<WakeMachineSettings> Machines { get; set; } = [];

    public List<WakeGroupSettings> Groups { get; set; } = [];

    /// <summary>Set once the section of the Server widget was looked into for addresses.</summary>
    public bool ServerAddressesTaken { get; set; }
}

/// <summary>The widget's settings and, kept apart from them, the SecureOn passwords.</summary>
public sealed class WakeSettingsSource
{
    private const string ServerSection = "server";
    private const string SecretPrefix = "wol/secureon/";

    private readonly IWidgetSettingsStore _store;
    private readonly IWidgetSecretStore _secrets;
    private WakeSettings? _current;

    public WakeSettingsSource(IWidgetSettingsStore store, IWidgetSecretStore secrets)
    {
        _store = store;
        _secrets = secrets;
        store.Reloaded += (_, _) =>
        {
            _current = null;
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Raised when what is stored for a machine changed.</summary>
    public event EventHandler? Changed;

    private WakeSettings Current => _current ??= Load();

    /// <summary>What is stored for a machine, or the defaults; a copy that <see cref="Save"/> takes back.</summary>
    public WakeMachineSettings For(string machineId) =>
        Current.Machines.FirstOrDefault(entry => entry.MachineId == machineId)?.Clone() ?? new WakeMachineSettings { MachineId = machineId };

    public void Save(WakeMachineSettings entry)
    {
        var machines = Current.Machines;
        var copy = entry.Clone();
        copy.Bound();
        var index = machines.FindIndex(existing => existing.MachineId == copy.MachineId);
        if (index >= 0)
        {
            machines[index] = copy;
        }
        else
        {
            machines.Add(copy);
        }

        _store.Save(WakeOnLanWidget.WidgetId, Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The groups in the order they were added; copies that <see cref="SaveGroup"/> takes back.</summary>
    public IReadOnlyList<WakeGroupSettings> Groups => [.. Current.Groups.Select(group => group.Clone())];

    public WakeGroupSettings? Group(string groupId) => Current.Groups.FirstOrDefault(group => group.Id == groupId)?.Clone();

    public void SaveGroup(WakeGroupSettings group)
    {
        var copy = group.Clone();
        copy.Bound();
        var index = Current.Groups.FindIndex(existing => existing.Id == copy.Id);
        if (index >= 0)
        {
            Current.Groups[index] = copy;
        }
        else
        {
            Current.Groups.Add(copy);
        }

        _store.Save(WakeOnLanWidget.WidgetId, Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveGroup(string groupId)
    {
        if (Current.Groups.RemoveAll(group => group.Id == groupId) > 0)
        {
            _store.Save(WakeOnLanWidget.WidgetId, Current);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public string? ReadPassword(string machineId) => _secrets.Read(SecretPrefix + machineId);

    /// <summary>Keeps the password in the secret store, or forgets it; the settings only note that there is one.</summary>
    public void SetPassword(string machineId, string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            _secrets.Delete(SecretPrefix + machineId);
        }
        else
        {
            _secrets.Write(SecretPrefix + machineId, password.Trim());
        }

        var entry = For(machineId);
        entry.HasPassword = !string.IsNullOrWhiteSpace(password);
        Save(entry);
    }

    private WakeSettings Load()
    {
        var settings = _store.Load<WakeSettings>(WakeOnLanWidget.WidgetId);
        settings.Machines ??= [];
        settings.Machines.RemoveAll(entry => string.IsNullOrEmpty(entry?.MachineId));
        foreach (var entry in settings.Machines)
        {
            entry.Bound();
        }

        settings.Groups ??= [];
        settings.Groups.RemoveAll(group => group is null || (string.IsNullOrWhiteSpace(group.Id) && string.IsNullOrWhiteSpace(group.Name)));
        foreach (var group in settings.Groups)
        {
            group.Bound();
        }

        settings.Groups = [.. settings.Groups.DistinctBy(group => group.Id)];

        if (!settings.ServerAddressesTaken)
        {
            TakeOverFromServer(settings);
        }

        return settings;
    }

    // Once: addresses found in the settings section of the Server widget are copied. That section is only read,
    // and what is already known here stays.
    private void TakeOverFromServer(WakeSettings settings)
    {
        foreach (var use in _store.Load<ServerSettings>(ServerSection).Machines ?? [])
        {
            var mac = Entered(use?.MacAddress);
            var broadcast = Entered(use?.BroadcastAddress);
            if (string.IsNullOrEmpty(use?.MachineId) || (mac is null && broadcast is null))
            {
                continue;
            }

            var entry = settings.Machines.FirstOrDefault(existing => existing.MachineId == use.MachineId);
            if (entry is null)
            {
                entry = new WakeMachineSettings { MachineId = use.MachineId };
                settings.Machines.Add(entry);
            }

            if (entry.MacAddress is null && mac is not null)
            {
                entry.MacAddress = mac;
                entry.MacFrom = MacSource.Server;
            }

            entry.BroadcastAddress ??= broadcast;
        }

        settings.ServerAddressesTaken = true;
        _store.Save(WakeOnLanWidget.WidgetId, settings);
    }

    private static string? Entered(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // As much of the Server widget's settings as is of interest here.
    internal sealed class ServerSettings
    {
        public List<ServerMachine>? Machines { get; set; }
    }

    internal sealed class ServerMachine
    {
        public string? MachineId { get; set; }

        public string? MacAddress { get; set; }

        public string? BroadcastAddress { get; set; }
    }
}
