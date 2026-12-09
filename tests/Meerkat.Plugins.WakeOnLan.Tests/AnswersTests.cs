using System.Net;
using Meerkat.Plugins.WakeOnLan.Net;

namespace Meerkat.Plugins.WakeOnLan.Tests;

public class AnswersTests
{
    private const string Table = """
        IP address       HW type     Flags       HW address            Mask     Device
        192.168.1.20     0x1         0x2         aa:bb:cc:dd:ee:01     *        enp3s0
        192.168.1.21     0x1         0x0         00:00:00:00:00:00     *        enp3s0
        192.168.1.22     0x1         0x2         aa:bb:cc:dd:ee:02     *        enp3s0
        192.168.1.22     0x1         0x2         aa:bb:cc:dd:ee:03     *        wlp2s0
        192.168.1.200    0x1         0x2         aa:bb:cc:dd:ee:04     *        enp3s0
        """;

    [Theory]
    [InlineData("192.168.1.20", "AABBCCDDEE01")]
    [InlineData("192.168.1.21", null)]
    [InlineData("192.168.1.22", null)]
    [InlineData("192.168.1.2", null)]
    public void Neighbour_IsTakenOnlyWhereTheTableIsSure(string address, string? expected) =>
        Assert.Equal(expected, Answers.ReadNeighbour(Table, IPAddress.Parse(address))?.ToString());

    // What "arp -a" tells on Windows, with the type of an entry in English and in German.
    private const string WindowsTable = """

        Interface: 192.168.1.30 --- 0x7
          Internet Address      Physical Address      Type
          192.168.1.1           aa-bb-cc-dd-ee-11     dynamic
          192.168.1.20          aa-bb-cc-dd-ee-01     dynamisch
          192.168.1.21          00-00-00-00-00-00     invalid
          192.168.1.22          aa-bb-cc-dd-ee-02     dynamic
          192.168.1.255         ff-ff-ff-ff-ff-ff     static
          224.0.0.22            01-00-5e-00-00-16     static

        Interface: 10.0.0.30 --- 0x9
          Internet Address      Physical Address      Type
          192.168.1.22          aa-bb-cc-dd-ee-03     dynamic
          192.168.1.1           aa-bb-cc-dd-ee-11     dynamic
        """;

    [Theory]
    [InlineData("192.168.1.1", "AABBCCDDEE11")]
    [InlineData("192.168.1.20", "AABBCCDDEE01")]
    [InlineData("192.168.1.21", null)]
    [InlineData("192.168.1.22", null)]
    [InlineData("192.168.1.255", null)]
    [InlineData("224.0.0.22", null)]
    [InlineData("192.168.1.2", null)]
    public void Neighbour_IsReadFromTheTableOfWindowsToo(string address, string? expected) =>
        Assert.Equal(expected, Answers.ReadNeighbour(WindowsTable.Replace("\r", string.Empty, StringComparison.Ordinal), IPAddress.Parse(address))?.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("\n\nNo ARP Entries Found.\n")]
    [InlineData("192.168.1.20 aa-bb-cc-dd-ee-01")]
    public void Neighbour_IsNotMadeUp(string table) => Assert.Null(Answers.ReadNeighbour(table, IPAddress.Parse("192.168.1.20")));

    [Fact]
    public void Neighbour_OfTheTableOfThisComputer_IsReadWithoutFailing()
    {
        var table = Meerkat.Plugins.WakeOnLan.Waking.MachineInspector.ReadSystemNeighbours();

        Assert.NotNull(table);
        _ = Answers.ReadNeighbour(table, IPAddress.Parse("192.168.1.20"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("mac=aa:bb:cc:dd:ee:01")]
    [InlineData("dev=eth0; reboot\nmac=aa:bb:cc:dd:ee:01")]
    public void Card_NeedsAPlainDeviceName(string output) => Assert.Null(Answers.ReadCard(output));

    [Theory]
    [InlineData("00:00:00:00:00:00")]
    [InlineData("ff:ff:ff:ff:ff:ff")]
    [InlineData("nonsense")]
    public void Card_HasNoAddressWhereNoneOfACardIsGiven(string mac) => Assert.Null(Answers.ReadCard($"dev=eth0\nmac={mac}")!.Address);

    [Theory]
    [InlineData("dev=eth0\nSupports Wake-on: pumbg\nWake-on: g", WakeVerdict.Enabled, "eth0 of tower is set to wake on magic packets.")]
    [InlineData("dev=eth0\nSupports Wake-on: pumbg\nWake-on: d", WakeVerdict.Disabled, "eth0 of tower is set not to wake on magic packets.")]
    [InlineData("dev=eth0\nSupports Wake-on: d", WakeVerdict.Unsupported, "eth0 of tower cannot wake on magic packets.")]
    [InlineData("dev=eth0", WakeVerdict.Unknown, "Cannot be known without root whether eth0 of tower wakes on magic packets.")]
    [InlineData("meerkat-no-device", WakeVerdict.Unknown, "tower named no network card, so nothing can be said.")]
    public void Wake_SaysNoMoreThanTheMachineTold(string output, WakeVerdict verdict, string text)
    {
        var check = Answers.ReadWake("tower", output);

        Assert.Equal((verdict, text), (check.Verdict, check.Text));
        Assert.Contains("firmware", check.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void Wake_WarnsAboutWiFi() =>
        Assert.Contains("Wi-Fi", Answers.ReadWake("tower", "dev=wlp2s0\nwireless=1").Details, StringComparison.Ordinal);
}
