using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.ViewModels;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>The two made-up machines as a group "Lab", with programs that exist nowhere.</summary>
internal static class Lab
{
    public const string Id = "lab";
    public const string PiMac = "10:22:33:44:55:66";

    public static ProgramCommand Down { get; } = new() { Program = Fake.Program("lab-down") };

    public static ProgramCommand Check { get; } = new() { Program = Fake.Program("lab-down"), Arguments = ["--check"] };

    public static ProgramCommand Up { get; } = new() { Program = Fake.Program("lab-up") };

    /// <summary>Without waiting for the machines unless asked for, so that only the programs take time.</summary>
    public static Setup Setup(Action<WakeGroupSettings>? configure = null, int waitSeconds = 0, Action<WakeSettings>? arrange = null)
    {
        var group = new WakeGroupSettings { Id = Id, Name = "Lab", MachineIds = ["relay", "tower"], ShutdownProgram = Down };
        configure?.Invoke(group);
        return new Setup(configure: entry => entry.WaitSeconds = waitSeconds, arrange: store =>
        {
            var settings = store.Load<WakeSettings>("wol");
            settings.Machines.Add(new() { MachineId = "relay", MacAddress = PiMac, WaitSeconds = waitSeconds });
            settings.Groups.Add(group);
            arrange?.Invoke(settings);
            store.Save("wol", settings);
        });
    }

    public static GroupViewModel Group(this Setup setup) => setup.ViewModel.Groups.Single(group => group.Id == Id);

    public static WakeGroupSettings StoredGroup(this Setup setup) => setup.Store.Load<WakeSettings>("wol").Groups.Single(group => group.Id == Id);

    /// <summary>The MAC addresses the packets were for, in the order they were sent, each once.</summary>
    public static List<string> Woken(this Setup setup) =>
        [.. setup.Sender.Sent.Select(sent => Convert.ToHexString(sent.Packet[6..12])).Distinct()];
}

/// <summary>Paths of programs that exist nowhere, as full paths on the system the tests run on.</summary>
internal static class Fake
{
    public static string Root => OperatingSystem.IsWindows() ? @"C:\opt\fake" : "/opt/fake";

    public static string Program(string name) => Path.Combine(Root, name);
}
