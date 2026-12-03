using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Meerkat.Plugins.WakeOnLan.Net;

namespace Meerkat.Plugins.WakeOnLan.Tests;

public class MagicPacketTests
{
    private static readonly PhysicalAddress Mac = PhysicalAddress.Parse("AABBCCDDEE0F");

    [Theory]
    [InlineData("aa:bb:cc:dd:ee:0f")]
    [InlineData(" AA-BB-CC-DD-EE-0F ")]
    [InlineData("aabbccddee0f")]
    public void MacAddress_IsReadInTheUsualForms(string text)
    {
        Assert.True(MagicPacket.TryParseMacAddress(text, out var address));
        Assert.Equal("aa:bb:cc:dd:ee:0f", MagicPacket.Format(address));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("aa:bb:cc:dd:ee")]
    [InlineData("aa:bb:cc:dd:ee:ff:00")]
    [InlineData("aa:bb-cc:dd:ee:ff")]
    [InlineData("aa:bbccddeeff")]
    [InlineData("gg:bb:cc:dd:ee:ff")]
    [InlineData("aa:bb:cc:dd:ee:ff; reboot")]
    public void MacAddress_OtherTextIsRefused(string? text) => Assert.False(MagicPacket.TryParseMacAddress(text, out _));

    [Theory]
    [InlineData(null, "255.255.255.255")]
    [InlineData("  ", "255.255.255.255")]
    [InlineData(" 192.168.1.255 ", "192.168.1.255")]
    public void BroadcastAddress_HasADefault(string? text, string expected)
    {
        Assert.True(MagicPacket.TryParseBroadcastAddress(text, out var address));
        Assert.Equal(expected, address.ToString());
    }

    [Theory]
    [InlineData("192.168.1")]
    [InlineData("10")]
    [InlineData("192.168.1.256")]
    [InlineData("::1")]
    [InlineData("tower.local")]
    [InlineData("192.168.1.255 && true")]
    public void BroadcastAddress_OtherTextIsRefused(string text) => Assert.False(MagicPacket.TryParseBroadcastAddress(text, out _));

    [Theory]
    [InlineData("01:23:45:67:89:ab", "0123456789AB")]
    [InlineData("192.168.0.1", "C0A80001")]
    public void Password_IsSixBytesOrFour(string text, string expected)
    {
        Assert.True(MagicPacket.TryParsePassword(text, out var password));
        Assert.Equal(expected, Convert.ToHexString(password));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("secret")]
    [InlineData("1.2.3")]
    public void Password_OtherTextIsRefused(string? text) => Assert.False(MagicPacket.TryParsePassword(text, out _));

    [Fact]
    public void Packet_IsSixTimesFfAndSixteenTimesTheAddress()
    {
        var packet = MagicPacket.Build(Mac);

        Assert.Equal(102, packet.Length);
        Assert.All(packet.Take(6), value => Assert.Equal(0xFF, value));
        Assert.Equal(16, packet.Skip(6).Chunk(6).Count(chunk => chunk.SequenceEqual(Mac.GetAddressBytes())));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void Packet_EndsWithTheSecureOnPassword(int length)
    {
        byte[] password = [.. Enumerable.Range(1, length).Select(value => (byte)value)];

        var packet = MagicPacket.Build(Mac, password);

        Assert.Equal(102 + length, packet.Length);
        Assert.Equal(password, packet[102..]);
        Assert.Equal(MagicPacket.Build(Mac), packet[..102]);
    }

    [Fact]
    public void Packet_RefusesAPasswordOfAnotherLength() => Assert.Throws<ArgumentException>(() => MagicPacket.Build(Mac, new byte[5]));

    [Fact]
    public async Task Sender_SendsWhatItIsGiven()
    {
        // Over loopback only: no network sees the packet.
        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var packet = MagicPacket.Build(Mac);

        await new UdpPacketSender().SendAsync(packet, (IPEndPoint)receiver.Client.LocalEndPoint!, timeout.Token);

        Assert.Equal(packet, (await receiver.ReceiveAsync(timeout.Token)).Buffer);
    }
}
