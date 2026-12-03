using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Meerkat.Plugins.WakeOnLan.Net;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.Waking;

/// <summary>A MAC address that was found, or why none was.</summary>
public sealed record MacReading(PhysicalAddress? Address, MacSource Source, string Text);

/// <summary>Asks a machine about its network card, and this computer what it saw of it. Nothing is changed anywhere.</summary>
public sealed class MachineInspector(
    ISshClient ssh,
    MachineRegistry machines,
    Func<string> readNeighbours,
    Func<string, CancellationToken, Task<IPAddress[]>> resolve)
{
    private const string NeighbourTable = "/proc/net/arp";

    public static string ReadSystemNeighbours() => File.Exists(NeighbourTable) ? File.ReadAllText(NeighbourTable) : string.Empty;

    /// <summary>Over SSH while the machine answers, else from the neighbour table of this computer.</summary>
    public async Task<MacReading> ReadMacAsync(SshMachine machine, CancellationToken cancellationToken)
    {
        var (output, problem) = await RunAsync(machine, RemoteScripts.ReadMac(), cancellationToken);
        if (output is not null)
        {
            if (Answers.ReadCard(output) is { Address: { } address } card)
            {
                return new MacReading(
                    address,
                    MacSource.Machine,
                    $"Read from the machine, card {card.Device}.{(card.IsWireless ? " This is a Wi-Fi card; most computers cannot be woken over Wi-Fi." : string.Empty)}");
            }

            problem = "The machine named no network card.";
        }

        return await ReadNeighbourAsync(machine, cancellationToken) is { } neighbour
            ? new MacReading(neighbour, MacSource.Neighbours, "Found in the neighbour table of this computer.")
            : new MacReading(null, MacSource.Entered, $"The MAC address could not be read: {problem}");
    }

    public async Task<WakeCheck> CheckAsync(SshMachine machine, CancellationToken cancellationToken)
    {
        var (output, problem) = await RunAsync(machine, RemoteScripts.CheckWake(), cancellationToken);
        return output is not null
            ? Answers.ReadWake(machine.DisplayName, output)
            : new WakeCheck(WakeVerdict.Unknown, $"{machine.DisplayName} could not be asked: {problem}", "It has to be on and reachable over SSH for this.");
    }

    private async Task<(string? Output, string? Problem)> RunAsync(SshMachine machine, string command, CancellationToken cancellationToken)
    {
        try
        {
            var result = await ssh.RunAsync(machines.GetTarget(machine), command, HostKeyPolicy.Strict, cancellationToken);
            if (result.ExitCode == 0)
            {
                return (result.Output, null);
            }

            return (null, result.ExitCode == SshFailure.ConnectionFailedExitCode
                ? SshFailure.Classify(result.Error).Message
                : "The machine could not run the question; it needs a Linux with sh.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, exception.Message);
        }
    }

    // Only for an address this computer reaches directly is there an entry; an alias of the SSH
    // configuration does not resolve and finds none.
    private async Task<PhysicalAddress?> ReadNeighbourAsync(SshMachine machine, CancellationToken cancellationToken)
    {
        try
        {
            var name = machine.Address.Trim();
            var addresses = IPAddress.TryParse(name, out var literal) ? [literal] : await resolve(name, cancellationToken);
            var table = readNeighbours();
            return addresses
                .Where(address => address.AddressFamily == AddressFamily.InterNetwork)
                .Select(address => Answers.ReadNeighbour(table, address))
                .FirstOrDefault(found => found is not null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
