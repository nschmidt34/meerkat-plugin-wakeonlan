using System.ComponentModel;
using System.Diagnostics;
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
    private static readonly TimeSpan ArpTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The neighbour table of this computer as text, for <see cref="Answers.ReadNeighbour"/>: <c>/proc/net/arp</c>
    /// on Linux, the output of <c>arp -a</c> on Windows. Empty where it cannot be read; never throws.
    /// </summary>
    public static string ReadSystemNeighbours() => OperatingSystem.IsWindows() ? RunArp() : ReadFile();

    private static string ReadFile()
    {
        try
        {
            return File.Exists(NeighbourTable) ? File.ReadAllText(NeighbourTable) : string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    // The program of the system by its full name, started without a shell and without a window: no folder of PATH
    // or the current folder decides which "arp" runs.
    private static string RunArp()
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "arp.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.ArgumentList.Add("-a");
            using var process = Process.Start(start);
            if (process is null)
            {
                return string.Empty;
            }

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(ArpTimeout) || !output.Wait(ArpTimeout))
            {
                process.Kill(entireProcessTree: true);
                return string.Empty;
            }

            return process.ExitCode == 0 ? output.Result : string.Empty;
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException or NotSupportedException)
        {
            return string.Empty;
        }
    }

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
            // A program may be run to read it, which is not for the thread of the window.
            var table = await Task.Run(readNeighbours, cancellationToken);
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
