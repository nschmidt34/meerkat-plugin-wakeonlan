using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.WakeOnLan.Net;

/// <summary>The Wake-on-LAN packet and what is typed in to build and address it.</summary>
public static class MagicPacket
{
    public const string DefaultBroadcastAddress = "255.255.255.255";

    private const int MacLength = 6;
    private const int Repetitions = 16;

    // Not [GeneratedRegex], here and elsewhere: the names it generates depend on the folder of the build, and
    // a Meerkat with plugin approval approves exactly the bytes of the plugin.
    private static readonly Regex MacPattern = new(@"^[0-9A-Fa-f]{2}([:\-]?)(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}\z", RegexOptions.CultureInvariant);

    // IPAddress.TryParse also takes "10" or "192.168.1", which nobody means.
    private static readonly Regex IPv4Pattern = new(@"^(?:[0-9]{1,3}\.){3}[0-9]{1,3}\z", RegexOptions.CultureInvariant);

    /// <summary>Six bytes in hexadecimal, separated by ":" or "-" throughout, or not at all.</summary>
    public static bool TryParseMacAddress(string? text, out PhysicalAddress address)
    {
        address = PhysicalAddress.None;
        if (text is null || !MacPattern.IsMatch(text.Trim()))
        {
            return false;
        }

        address = new PhysicalAddress(Convert.FromHexString(
            text.Trim().Replace(":", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal)));
        return true;
    }

    public static string Format(PhysicalAddress address) =>
        string.Join(':', address.GetAddressBytes().Select(value => value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>An IPv4 address written in full; nothing means <see cref="DefaultBroadcastAddress"/>.</summary>
    public static bool TryParseBroadcastAddress(string? text, out IPAddress address)
    {
        var typed = string.IsNullOrWhiteSpace(text) ? DefaultBroadcastAddress : text.Trim();
        if (IPv4Pattern.IsMatch(typed) && IPAddress.TryParse(typed, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            address = parsed;
            return true;
        }

        address = IPAddress.Broadcast;
        return false;
    }

    /// <summary>A SecureOn password: six bytes written like a MAC address, or four written like an IPv4 address.</summary>
    public static bool TryParsePassword(string? text, out byte[] password)
    {
        if (TryParseMacAddress(text, out var six))
        {
            password = six.GetAddressBytes();
            return true;
        }

        if (text is not null && IPv4Pattern.IsMatch(text.Trim()) && IPAddress.TryParse(text.Trim(), out var four))
        {
            password = four.GetAddressBytes();
            return true;
        }

        password = [];
        return false;
    }

    /// <summary>Six bytes of 0xFF, sixteen times the address, then the SecureOn password if there is one.</summary>
    public static byte[] Build(PhysicalAddress address, ReadOnlySpan<byte> password = default)
    {
        var mac = address.GetAddressBytes();
        if (mac.Length != MacLength)
        {
            throw new ArgumentException("A MAC address has six bytes.", nameof(address));
        }

        if (password.Length is not (0 or 4 or 6))
        {
            throw new ArgumentException("A SecureOn password has four or six bytes.", nameof(password));
        }

        var packet = new byte[MacLength * (Repetitions + 1) + password.Length];
        packet.AsSpan(0, MacLength).Fill(0xFF);
        for (var index = 1; index <= Repetitions; index++)
        {
            mac.CopyTo(packet, index * MacLength);
        }

        password.CopyTo(packet.AsSpan(MacLength * (Repetitions + 1)));
        return packet;
    }
}
