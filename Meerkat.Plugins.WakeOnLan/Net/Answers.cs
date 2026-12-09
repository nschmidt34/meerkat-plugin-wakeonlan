using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Meerkat.Plugins.WakeOnLan.Net;

/// <summary>The network card of a machine as it told about itself.</summary>
public sealed record CardReading(string Device, bool IsWireless, PhysicalAddress? Address);

public enum WakeVerdict
{
    /// <summary>The card wakes the machine on a magic packet.</summary>
    Enabled,

    /// <summary>The card could, but is set not to.</summary>
    Disabled,

    /// <summary>The card cannot.</summary>
    Unsupported,

    /// <summary>Only root is told.</summary>
    Unknown,
}

public sealed record WakeCheck(WakeVerdict Verdict, string Text, string Details);

/// <summary>Reads what the scripts and the neighbour table of this computer say.</summary>
internal static class Answers
{
    private const int CompleteEntry = 0x2;

    private static readonly Regex DevicePattern = new(@"^[A-Za-z0-9_.\-]{1,32}\z", RegexOptions.CultureInvariant);

    /// <summary>Null where the machine named no network card.</summary>
    public static CardReading? ReadCard(string output)
    {
        var values = Values(output);
        if (!values.TryGetValue("dev", out var device) || !DevicePattern.IsMatch(device))
        {
            return null;
        }

        PhysicalAddress? address = null;
        if (values.TryGetValue("mac", out var text) && MagicPacket.TryParseMacAddress(text, out var parsed) && IsCard(parsed))
        {
            address = parsed;
        }

        return new CardReading(device, values.ContainsKey("wireless"), address);
    }

    /// <summary>
    /// The address that the neighbour table of this computer has for an IPv4 address: <c>/proc/net/arp</c> on
    /// Linux, the output of <c>arp -a</c> on Windows. Both are read by what a line looks like, not by the system
    /// that reads them, so that either can be tried anywhere.
    /// </summary>
    public static PhysicalAddress? ReadNeighbour(string table, IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        var found = table.Split('\n')
            .Select(line => line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
            .Select(fields => ReadNeighbourLine(fields, address))
            .OfType<PhysicalAddress>()
            .Distinct()
            .ToList();

        // Two answers for one address are no answer.
        return found.Count == 1 ? found[0] : null;
    }

    // Linux: IP address, HW type, flags, HW address, mask, device; only an entry with the flag "complete" counts.
    // Windows: Internet address, Physical address, Type; an entry that is no card is left out as below.
    private static PhysicalAddress? ReadNeighbourLine(string[] fields, IPAddress address)
    {
        if (fields.Length < 3 || fields[0] != address.ToString())
        {
            return null;
        }

        if (fields.Length >= 6 && fields[2].StartsWith("0x", StringComparison.Ordinal))
        {
            return (Convert.ToInt32(fields[2], 16) & CompleteEntry) != 0 && MagicPacket.TryParseMacAddress(fields[3], out var linux) && IsCard(linux)
                ? linux
                : null;
        }

        return MagicPacket.TryParseMacAddress(fields[1], out var windows) && IsCard(windows) ? windows : null;
    }

    /// <summary>What can be said about Wake-on-LAN from what a machine told, without claiming more.</summary>
    public static WakeCheck ReadWake(string machine, string output)
    {
        const string Firmware = "Whether the firmware (BIOS or UEFI) allows it cannot be checked from here: only waking the machine proves it.";
        var card = ReadCard(output);
        if (card is null)
        {
            return new WakeCheck(WakeVerdict.Unknown, $"{machine} named no network card, so nothing can be said.", Firmware);
        }

        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var supported = After(lines, "Supports Wake-on:");
        var set = After(lines, "Wake-on:");
        var details = new List<string>();
        if (card.IsWireless)
        {
            details.Add($"{card.Device} is a Wi-Fi card; most computers cannot be woken over Wi-Fi.");
        }

        WakeVerdict verdict;
        string text;
        if (supported is not null && !supported.Contains('g', StringComparison.Ordinal))
        {
            (verdict, text) = (WakeVerdict.Unsupported, $"{card.Device} of {machine} cannot wake on magic packets.");
        }
        else if (set is not null)
        {
            if (set.Contains('g', StringComparison.Ordinal))
            {
                (verdict, text) = (WakeVerdict.Enabled, $"{card.Device} of {machine} is set to wake on magic packets.");
            }
            else
            {
                (verdict, text) = (WakeVerdict.Disabled, $"{card.Device} of {machine} is set not to wake on magic packets.");
                details.Add($"Enable it there as root with \"ethtool -s {card.Device} wol g\", and permanently in the network configuration.");
            }
        }
        else
        {
            (verdict, text) = (WakeVerdict.Unknown, $"Cannot be known without root whether {card.Device} of {machine} wakes on magic packets.");
            var values = Values(output);
            if (values.TryGetValue("nm", out var networkManager) && networkManager.Length > 0)
            {
                details.Add($"NetworkManager has \"{Shown(networkManager)}\" for Wake-on-LAN on this connection"
                    + (networkManager.Contains("magic", StringComparison.Ordinal) ? ", which switches it on." : "."));
            }

            if (values.TryGetValue("wakeup", out var wakeup) && wakeup.Length > 0)
            {
                details.Add($"The system lists wake-up by this card as \"{Shown(wakeup)}\".");
            }

            details.Add($"As root, \"ethtool {card.Device}\" tells: \"Wake-on: g\" means it is on.");
        }

        details.Add(Firmware);
        return new WakeCheck(verdict, text, string.Join('\n', details));
    }

    private static bool IsCard(PhysicalAddress address)
    {
        var bytes = address.GetAddressBytes();

        // Neither empty nor an address that stands for several cards.
        return bytes.Any(value => value != 0) && (bytes[0] & 1) == 0;
    }

    private static string? After(IEnumerable<string> lines, string start) =>
        lines.FirstOrDefault(line => line.StartsWith(start, StringComparison.Ordinal)) is { } line ? line[start.Length..].Trim() : null;

    // Text of another machine, shown but never longer than a word or two.
    private static string Shown(string text) => text.Length > 40 ? text[..40] : text;

    private static Dictionary<string, string> Values(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals > 0)
            {
                values[line[..equals]] = line[(equals + 1)..];
            }
        }

        return values;
    }
}
