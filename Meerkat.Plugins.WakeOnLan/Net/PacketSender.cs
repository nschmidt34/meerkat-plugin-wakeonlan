using System.Net;
using System.Net.Sockets;

namespace Meerkat.Plugins.WakeOnLan.Net;

/// <summary>Sends a packet from this computer.</summary>
public interface IPacketSender
{
    Task SendAsync(byte[] packet, IPEndPoint destination, CancellationToken cancellationToken);
}

public sealed class UdpPacketSender : IPacketSender
{
    public async Task SendAsync(byte[] packet, IPEndPoint destination, CancellationToken cancellationToken)
    {
        using var client = new UdpClient(AddressFamily.InterNetwork);
        client.EnableBroadcast = true;
        await client.SendAsync(packet, destination, cancellationToken);
    }
}
