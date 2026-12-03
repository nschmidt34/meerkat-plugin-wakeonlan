using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Meerkat.Plugins.WakeOnLan.Net;

/// <summary>
/// The command that makes another machine send the packet, for a machine in a network this computer does not
/// reach by broadcast. It needs Python 3 there and no privileges. Nothing the user or a machine wrote is put
/// into it: only bytes written as hexadecimal, an IPv4 address written anew and numbers within bounds.
/// There is no way to hand it a SecureOn password, which anyone on the relay could read in the process list.
/// </summary>
public static class RelayCommand
{
    /// <summary>What the command prints once everything is sent.</summary>
    public const string SentMarker = "meerkat-wol-sent";

    // Holds no single quote, so that the shell hands it to Python as it is.
    private const string Script =
        "import socket,sys,time;a=sys.argv;p=bytes.fromhex(a[1]);"
        + "s=socket.socket(socket.AF_INET,socket.SOCK_DGRAM);s.setsockopt(socket.SOL_SOCKET,socket.SO_BROADCAST,1);"
        + "[(time.sleep(int(a[5])/1000 if i else 0),s.sendto(p,(a[2],int(a[3])))) for i in range(int(a[4]))];"
        + "print(\"" + SentMarker + "\")";

    public static string Build(PhysicalAddress address, IPAddress broadcast, int port, int packets, int intervalMilliseconds)
    {
        if (broadcast.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("The broadcast address has to be an IPv4 address.", nameof(broadcast));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        ArgumentOutOfRangeException.ThrowIfLessThan(packets, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(packets, Limits.MaximumPackets);
        ArgumentOutOfRangeException.ThrowIfNegative(intervalMilliseconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(intervalMilliseconds, Limits.MaximumIntervalMilliseconds);

        var packet = Convert.ToHexString(MagicPacket.Build(address));
        return string.Create(CultureInfo.InvariantCulture, $"python3 -c '{Script}' {packet} {broadcast} {port} {packets} {intervalMilliseconds}");
    }
}

/// <summary>What the numbers of the settings may be. A relay has to be done well before the SSH call gives up.</summary>
public static class Limits
{
    public const int MaximumPackets = 10;
    public const int MaximumIntervalMilliseconds = 1000;
    public const int MaximumWaitSeconds = 900;
}
