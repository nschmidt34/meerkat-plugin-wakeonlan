using System.Net;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.Tests;

public class ViewModelTests
{
    private const string CardAnswer = "dev=enp3s0\nmac=10:22:33:44:55:66\n";

    [Fact]
    public async Task MissingAddress_IsReadOnceTheTabIsShown_AndOnlyOnce()
    {
        var setup = new Setup(mac: null).Start();
        setup.Ssh.Respond = (target, _) => target.Address.StartsWith("tower", StringComparison.Ordinal) ? FakeSsh.Answer(0, CardAnswer) : FakeSsh.NoAnswer;
        setup.ViewModel.SetAttached(true);
        Assert.Empty(setup.Ssh.Calls);

        setup.Overlay.Set(isVisible: true, isPanelOpen: true);
        await setup.ViewModel.Reading;

        Assert.Equal(("10:22:33:44:55:66", MacSource.Machine), (setup.Stored().MacAddress, setup.Stored().MacFrom));
        Assert.Equal("10:22:33:44:55:66", setup.Tower.MacText);
        Assert.Equal("Read from the machine.", setup.Tower.MacHint);
        Assert.Equal("1 of 2 set up", setup.ViewModel.Summary);
        Assert.Equal(2, setup.Ssh.Calls.Count);
        Assert.All(setup.Ssh.Calls, call => Assert.Equal(HostKeyPolicy.Strict, call.Policy));

        // The pi did not answer; it is not asked again each time the tab is looked at.
        setup.Overlay.Set(isVisible: true, isPanelOpen: false);
        setup.Overlay.Set(isVisible: true, isPanelOpen: true);
        await setup.ViewModel.Reading;
        Assert.Equal(2, setup.Ssh.Calls.Count);
        Assert.All(setup.ViewModel.Machines, machine => Assert.Null(machine.Note));
    }

    [Fact]
    public async Task AddressEnteredByHand_IsNotReadOverUnasked()
    {
        var setup = new Setup().Start();
        setup.Ssh.Respond = (_, _) => FakeSsh.Answer(0, CardAnswer);
        setup.ViewModel.SetAttached(true);
        setup.Overlay.Set(isVisible: true, isPanelOpen: true);
        await setup.ViewModel.Reading;
        Assert.Equal(Setup.Mac, setup.Stored().MacAddress);

        await setup.Tower.ReadCommand.ExecuteAsync(null);

        Assert.Equal(Setup.Mac, setup.Stored().MacAddress);
        Assert.Equal("Read from the machine, card enp3s0. It says 10:22:33:44:55:66, but aa:bb:cc:dd:ee:ff is entered.", setup.Tower.Note);
        Assert.Equal("Use 10:22:33:44:55:66", setup.Tower.SuggestionText);

        setup.Tower.UseSuggestedCommand.Execute(null);

        Assert.Equal(("10:22:33:44:55:66", MacSource.Machine), (setup.Stored().MacAddress, setup.Stored().MacFrom));
        Assert.False(setup.Tower.HasSuggestion);
    }

    [Fact]
    public async Task Address_ComesFromTheNeighbourTableWhereTheMachineDoesNotSay()
    {
        var setup = new Setup(mac: null).Start();
        setup.Neighbours = "IP address HW type Flags HW address Mask Device\n192.168.1.20 0x1 0x2 10:22:33:44:55:66 * enp3s0\n";
        setup.Resolved = [IPAddress.Parse("192.168.1.20")];

        await setup.Tower.ReadCommand.ExecuteAsync(null);

        Assert.Equal(("10:22:33:44:55:66", MacSource.Neighbours), (setup.Stored().MacAddress, setup.Stored().MacFrom));
        Assert.Equal("10:22:33:44:55:66. Found in the neighbour table of this computer.", setup.Tower.Note);
    }

    [Fact]
    public async Task Address_ThatCannotBeRead_IsSaidSo()
    {
        var setup = new Setup(mac: null).Start();

        await setup.Tower.ReadCommand.ExecuteAsync(null);

        Assert.True(setup.Tower.IsNoteFailure);
        Assert.Equal("The MAC address could not be read: SSH timeout", setup.Tower.Note);
        Assert.Null(setup.Stored().MacAddress);
    }

    [Fact]
    public void Fields_AreStoredOnlyWhileAllOfThemAreGood()
    {
        var setup = new Setup(mac: null).Start();
        var tower = setup.Tower;

        tower.MacText = "aa:bb";
        Assert.Equal("'aa:bb' is not a MAC address such as aa:bb:cc:dd:ee:ff.", tower.Error);
        tower.PortText = "7";
        Assert.Equal((null, 9), (setup.Stored().MacAddress, setup.Stored().Port));

        tower.MacText = " AA-BB-CC-DD-EE-01 ";
        Assert.Null(tower.Error);
        Assert.Equal(("AA-BB-CC-DD-EE-01", 7, MacSource.Entered), (setup.Stored().MacAddress, setup.Stored().Port, setup.Stored().MacFrom));
        Assert.Equal("aa:bb:cc:dd:ee:01", tower.AddressText);

        tower.PacketsText = "50";
        Assert.Equal("Packets are a number from 1 to 10.", tower.Error);
        tower.PacketsText = string.Empty;
        tower.IntervalText = "250";
        tower.WaitText = "0";
        tower.BroadcastText = "192.168.1.255";
        tower.Relay = tower.Relays.Single(choice => choice.Title == "pi");

        var stored = setup.Stored();
        Assert.Equal((3, 250, 0, "192.168.1.255", "relay"), (stored.Packets, stored.IntervalMilliseconds, stored.WaitSeconds, stored.BroadcastAddress, stored.RelayMachineId));

        tower.MacText = string.Empty;
        Assert.Null(setup.Stored().MacAddress);
        Assert.False(tower.HasMac);
    }

    [Fact]
    public void Password_IsStoredAndNeverShownAgain()
    {
        var setup = new Setup().Start();
        var tower = setup.Tower;

        tower.PasswordText = "hunter2";
        Assert.DoesNotContain("hunter2", tower.Error, StringComparison.Ordinal);
        Assert.Empty(setup.Store.Secrets);

        tower.PasswordText = "01:23:45:67:89:ab";

        Assert.Equal(string.Empty, tower.PasswordText);
        Assert.True(tower.HasPassword);
        Assert.Equal("stored; type to replace", tower.PasswordPlaceholder);
        Assert.Equal("01:23:45:67:89:ab", setup.Store.Secrets["wol/secureon/tower"]);
        Assert.Null(tower.RelayWarning);
        tower.Relay = tower.Relays.Single(choice => choice.Id == "relay");
        Assert.NotNull(tower.RelayWarning);

        tower.RemovePasswordCommand.Execute(null);

        Assert.False(tower.HasPassword);
        Assert.Empty(setup.Store.Secrets);
        Assert.Equal("relay", setup.Stored().RelayMachineId);
    }

    [Fact]
    public async Task Check_ShowsWhatCanBeKnown()
    {
        var setup = new Setup().Start();
        setup.Ssh.Respond = (_, _) => FakeSsh.Answer(0, "dev=enp3s0\nSupports Wake-on: pumbg\nWake-on: d\n");

        await setup.Tower.CheckCommand.ExecuteAsync(null);

        Assert.True(setup.Tower.IsNoteFailure);
        Assert.Equal("enp3s0 of tower is set not to wake on magic packets.", setup.Tower.Note);
        Assert.Contains("ethtool -s enp3s0 wol g", setup.Tower.NoteDetails, StringComparison.Ordinal);
        Assert.DoesNotContain("sudo", Assert.Single(setup.Ssh.Calls).Command, StringComparison.Ordinal);

        setup.Ssh.Respond = (_, _) => FakeSsh.NoAnswer;
        await setup.Tower.CheckCommand.ExecuteAsync(null);

        Assert.Equal("tower could not be asked: SSH timeout", setup.Tower.Note);
        Assert.False(setup.Tower.IsNoteFailure);
    }

    [Fact]
    public void Machines_FollowTheSharedList()
    {
        var setup = new Setup().Start();
        var tower = setup.Tower;
        tower.Relay = tower.Relays.Single(choice => choice.Id == "relay");

        setup.Machines.Save(new SshMachine { Id = "nas", Name = "nas", Address = "nas" });
        setup.Machines.Save(new SshMachine { Id = "tower", Name = "big tower", Address = "tower.example.internal" });

        Assert.Equal(["big tower", "pi", "nas"], setup.ViewModel.Machines.Select(machine => machine.Name));
        Assert.Same(tower, setup.Tower);
        Assert.Equal(["This computer", "pi", "nas"], tower.Relays.Select(choice => choice.Title));
        Assert.Equal("relay", tower.Relay!.Id);

        setup.Machines.Remove("relay");

        Assert.Equal("A machine that is no longer there", tower.Relay!.Title);
        Assert.Equal("relay", setup.Stored().RelayMachineId);
        Assert.Equal(2, setup.ViewModel.Machines.Count);
    }
}
