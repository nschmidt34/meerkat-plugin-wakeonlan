using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Meerkat.Plugins.WakeOnLan.Net;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>
/// What is run on other machines, tried with the shell and the Python of this computer where it has them, on
/// made-up folders and over loopback.
/// </summary>
public sealed class RemoteCommandTests : IDisposable
{
    private static readonly PhysicalAddress Mac = PhysicalAddress.Parse("AABBCCDDEE0F");

    private readonly string _folder = Directory.CreateTempSubdirectory("wol-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void RelayCommand_HoldsNothingButNumbersBesideItsFixedText()
    {
        var command = RelayCommand.Build(Mac, IPAddress.Parse("192.168.1.255"), 9, 3, 100);

        Assert.Matches(new Regex(@"^python3 -c '[^']+' (FF){6}(AABBCCDDEE0F){16} 192\.168\.1\.255 9 3 100\z"), command);
    }

    [Theory]
    [InlineData(0, 3, 100)]
    [InlineData(65536, 3, 100)]
    [InlineData(9, 0, 100)]
    [InlineData(9, 11, 100)]
    [InlineData(9, 3, -1)]
    [InlineData(9, 3, 1001)]
    public void RelayCommand_RefusesNumbersOutOfBounds(int port, int packets, int interval) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RelayCommand.Build(Mac, IPAddress.Broadcast, port, packets, interval));

    [Fact]
    public void RelayCommand_RefusesAnIPv6Address() =>
        Assert.Throws<ArgumentException>(() => RelayCommand.Build(Mac, IPAddress.IPv6Loopback, 9, 1, 0));

    [Fact]
    public async Task RelayCommand_SendsThePacketsAndSaysSo()
    {
        if (!HasShell)
        {
            return;
        }

        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var port = ((IPEndPoint)receiver.Client.LocalEndPoint!).Port;

        var output = Shell(RelayCommand.Build(Mac, IPAddress.Loopback, port, 3, 10));

        Assert.Equal(RelayCommand.SentMarker, output.Trim());
        for (var packet = 0; packet < 3; packet++)
        {
            Assert.Equal(MagicPacket.Build(Mac), (await receiver.ReceiveAsync(timeout.Token)).Buffer);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadMac_NamesTheCardTheConnectionCameInOn(bool isWireless)
    {
        if (!HasShell)
        {
            return;
        }

        Card("eth0", "aa:bb:cc:dd:ee:01");
        Card("eth1", "aa:bb:cc:dd:ee:02", isWireless);
        Program("ip", """
            case "$*" in
              "-o addr show") echo "2: eth0    inet 10.0.0.5/24 scope global eth0"; echo "3: eth1    inet 192.168.1.20/24 scope global eth1";;
              *) echo "default via 10.0.0.1 dev eth0 proto dhcp";;
            esac
            """);

        var card = Answers.ReadCard(Shell(RemoteScripts.ReadMac(Net), "192.168.1.9 50000 192.168.1.20 22"))!;

        Assert.Equal(("eth1", "AABBCCDDEE02", isWireless), (card.Device, card.Address!.ToString(), card.IsWireless));
    }

    [Fact]
    public void ReadMac_FallsBackToTheCardOfTheDefaultRoute_AlsoBelowABridge()
    {
        if (!HasShell)
        {
            return;
        }

        Card("eth0", "aa:bb:cc:dd:ee:01");
        Directory.CreateDirectory(Path.Combine(Net, "br0", "lower_eth0"));
        Program("ip", """
            case "$*" in
              "-o addr show") echo "5: wg0    inet 10.9.0.2/24 scope global wg0";;
              *) echo "default via 10.0.0.1 dev br0 proto static";;
            esac
            """);

        // Reached over a VPN, whose interface is no card of its own.
        var card = Answers.ReadCard(Shell(RemoteScripts.ReadMac(Net), "10.9.0.1 50000 10.9.0.2 22"))!;

        Assert.Equal(("eth0", "AABBCCDDEE01"), (card.Device, card.Address!.ToString()));
    }

    [Fact]
    public void ReadMac_SaysSoWhereThereIsNoCard()
    {
        if (!HasShell)
        {
            return;
        }

        Directory.CreateDirectory(Net);
        Program("ip", "true");

        var output = Shell(RemoteScripts.ReadMac(Net));

        Assert.Equal(RemoteScripts.NoDevice, output.Trim());
        Assert.Null(Answers.ReadCard(output));
    }

    [Fact]
    public void CheckWake_ReportsWhatTheToolsSay_WithoutChangingAnything()
    {
        if (!HasShell)
        {
            return;
        }

        Card("eth0", "aa:bb:cc:dd:ee:01");
        Directory.CreateDirectory(Path.Combine(Net, "eth0", "device", "power"));
        File.WriteAllText(Path.Combine(Net, "eth0", "device", "power", "wakeup"), "disabled\n");
        Program("ip", """[ "$1" = -4 ] && echo "default via 10.0.0.1 dev eth0" """);
        Program("ethtool", $"""echo "$@" >> {_folder}/ran; printf 'Settings for eth0:\n\tSpeed: 1000Mb/s\n' """);
        Program("nmcli", $"""
            echo "$@" >> {_folder}/ran
            case "$*" in
              *GENERAL.CONNECTION*) echo "Wired connection 1";;
              *) echo magic;;
            esac
            """);

        var check = Answers.ReadWake("tower", Shell(RemoteScripts.CheckWake(Net)));

        Assert.Equal(WakeVerdict.Unknown, check.Verdict);
        Assert.Equal("Cannot be known without root whether eth0 of tower wakes on magic packets.", check.Text);
        Assert.Contains("NetworkManager has \"magic\"", check.Details, StringComparison.Ordinal);
        Assert.Contains("\"disabled\"", check.Details, StringComparison.Ordinal);
        Assert.Equal(
            ["eth0", "-g GENERAL.CONNECTION device show eth0", "-g 802-3-ethernet.wake-on-lan connection show Wired connection 1"],
            File.ReadAllLines(Path.Combine(_folder, "ran")));
    }

    [Theory]
    [InlineData("RemoteScripts.ReadMac")]
    [InlineData("RemoteScripts.CheckWake")]
    public void Scripts_AreOneQuotedTextWithoutSudo(string script)
    {
        var command = script.EndsWith("ReadMac", StringComparison.Ordinal) ? RemoteScripts.ReadMac() : RemoteScripts.CheckWake();

        Assert.StartsWith("sh -c '", command, StringComparison.Ordinal);
        Assert.Equal(2, command.Count(character => character == '\''));
        Assert.DoesNotContain("sudo", command, StringComparison.Ordinal);
    }

    // The scripts are run by machines with Linux; to try them, this computer needs a POSIX shell. Without one, as
    // on most Windows computers, the tests that run them do nothing. What they read is tried with samples in
    // AnswersTests on every system.
    private static bool HasShell => File.Exists("/bin/sh");

    private string Net => Path.Combine(_folder, "net");

    private void Card(string name, string mac, bool isWireless = false)
    {
        var card = Path.Combine(Net, name);
        Directory.CreateDirectory(Path.Combine(card, "device"));
        File.WriteAllText(Path.Combine(card, "address"), mac + "\n");
        if (isWireless)
        {
            Directory.CreateDirectory(Path.Combine(card, "wireless"));
        }
    }

    private void Program(string name, string body)
    {
        var folder = Path.Combine(_folder, "bin");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body.Replace("\r", string.Empty, StringComparison.Ordinal) + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // As ssh does: the whole command as one text, run by a shell. The made-up programs come first.
    private string Shell(string command, string? connection = null)
    {
        var start = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(command);
        start.Environment["PATH"] = $"{_folder}/bin:/usr/bin:/bin";
        start.Environment["SSH_CONNECTION"] = connection ?? string.Empty;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"exit code {process.ExitCode}: {errors}");
        return output;
    }
}
