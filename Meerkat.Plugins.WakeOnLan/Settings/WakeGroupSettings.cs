using Meerkat.Plugins.WakeOnLan.Programs;

namespace Meerkat.Plugins.WakeOnLan.Settings;

/// <summary>Machines the user wakes and shuts down together.</summary>
public sealed class WakeGroupSettings
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>The machines of the shared list that "Wake all" wakes, in this order.</summary>
    public List<string> MachineIds { get; set; } = [];

    /// <summary>Run after the packets were sent; for what a packet from here does not wake.</summary>
    public ProgramCommand? WakeProgram { get; set; }

    /// <summary>What "Shut down all" runs on this computer; without one it is not offered.</summary>
    public ProgramCommand? ShutdownProgram { get; set; }

    /// <summary>Run before the question whether to shut down, which shows what it wrote.</summary>
    public ProgramCommand? CheckProgram { get; set; }

    /// <summary>A global hotkey for "Wake all"; null offers none.</summary>
    public string? WakeHotkey { get; set; }

    /// <summary>A global hotkey that asks whether to shut down; null offers none.</summary>
    public string? ShutdownHotkey { get; set; }

    public WakeGroupSettings Clone()
    {
        var copy = (WakeGroupSettings)MemberwiseClone();
        copy.MachineIds = [.. MachineIds];
        return copy;
    }

    // A settings file written by hand may say anything.
    internal void Bound()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? Id : Name.Trim();
        Id = string.IsNullOrWhiteSpace(Id) ? Name : Id.Trim();
        MachineIds = [.. (MachineIds ?? []).Where(id => !string.IsNullOrEmpty(id)).Distinct()];
        WakeProgram = ProgramCommand.Bound(WakeProgram);
        ShutdownProgram = ProgramCommand.Bound(ShutdownProgram);
        CheckProgram = ProgramCommand.Bound(CheckProgram);
        WakeHotkey = HotkeyText.Normalize(WakeHotkey);
        ShutdownHotkey = HotkeyText.Normalize(ShutdownHotkey);
    }
}
