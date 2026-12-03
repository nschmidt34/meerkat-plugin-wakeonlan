using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Widgets.Server.Settings;

namespace Meerkat.Plugins.WakeOnLan.Tests;

public class SettingsTests
{
    private readonly FakeStore _store = new();

    // A section of the Server widget with made-up address fields.
    private const string ServerSection = """
        {"Refresh":"Fast","Machines":[
          {"MachineId":"tower","Services":["docker"],"MayBeOff":true,"MacAddress":" aa:bb:cc:dd:ee:ff ","BroadcastAddress":"192.168.1.255",
           "MenuEntries":[{"Title":"Play","Program":"play"}]},
          {"MachineId":"den","MacAddress":"not-a-mac"},
          {"MachineId":"nas","Services":[]},
          {"MachineId":"pi","BroadcastAddress":"10.0.0.255"},
          null
        ]}
        """;

    [Fact]
    public void Addresses_AreTakenOverFromTheServerWidget_WithoutTouchingItsSettings()
    {
        _store.Settings["server"] = ServerSection;
        var source = new WakeSettingsSource(_store, _store);

        var tower = source.For("tower");

        Assert.Equal(("aa:bb:cc:dd:ee:ff", "192.168.1.255", MacSource.Server), (tower.MacAddress, tower.BroadcastAddress, tower.MacFrom));
        Assert.Equal((9, 3, 100, 120), (tower.Port, tower.Packets, tower.IntervalMilliseconds, tower.WaitSeconds));

        // What is no address is kept all the same, to be seen and corrected.
        Assert.Equal("not-a-mac", source.For("den").MacAddress);
        Assert.Equal("10.0.0.255", source.For("pi").BroadcastAddress);
        Assert.Null(source.For("nas").MacAddress);
        Assert.Equal(ServerSection, _store.Settings["server"]);
        Assert.Equal(["wol"], _store.Saved);
        Assert.Equal(["tower", "den", "pi"], _store.Load<WakeSettings>("wol").Machines.Select(entry => entry.MachineId));
    }

    [Fact]
    public void Addresses_AreTakenOverOnceOnly()
    {
        _store.Settings["server"] = ServerSection;
        var source = new WakeSettingsSource(_store, _store);
        var tower = source.For("tower");
        tower.MacAddress = null;
        source.Save(tower);

        _store.Reload();
        Assert.Null(source.For("tower").MacAddress);
        Assert.Null(new WakeSettingsSource(_store, _store).For("tower").MacAddress);
    }

    [Fact]
    public void WhatIsKnownAlready_StaysAtTheTakingOver()
    {
        _store.Settings["server"] = ServerSection;
        _store.Save("wol", new WakeSettings { Machines = [new() { MachineId = "tower", MacAddress = "11:22:33:44:55:66", Port = 7 }] });

        var tower = new WakeSettingsSource(_store, _store).For("tower");

        Assert.Equal(("11:22:33:44:55:66", "192.168.1.255", 7, MacSource.Entered), (tower.MacAddress, tower.BroadcastAddress, tower.Port, tower.MacFrom));
    }

    [Fact]
    public void WithoutAnythingToTakeOver_NothingIsMadeUp()
    {
        var source = new WakeSettingsSource(_store, _store);

        Assert.Null(source.For("tower").MacAddress);
        Assert.False(_store.Settings.ContainsKey("server"));
        Assert.True(_store.Load<WakeSettings>("wol").ServerAddressesTaken);
    }

    [Fact]
    public void TheServerWidget_KeepsTheAddressesWhenItStoresItsSettings()
    {
        // Only a Server widget with these fields keeps them when it saves; one without them, as in the public
        // Meerkat tree, drops them with the next save, so there is nothing to check there.
        if (typeof(ServerMachineUse).GetProperty("MacAddress") is null)
        {
            return;
        }

        // The other order: the Server widget saves before the plugin was ever installed.
        _store.Settings["server"] = ServerSection.Replace(",\n  null", string.Empty, StringComparison.Ordinal);
        var server = new ServerSettingsSource(_store);
        server.Current.Refresh = RefreshRate.Economical;

        server.Save();

        var tower = new WakeSettingsSource(_store, _store).For("tower");
        Assert.Equal(("aa:bb:cc:dd:ee:ff", "192.168.1.255"), (tower.MacAddress, tower.BroadcastAddress));
        var kept = _store.Load<ServerWidgetSettings>("server").Machines[0];
        Assert.Equal((true, "docker", "Play"), (kept.MayBeOff, kept.Services.Single(), kept.MenuEntries.Single().Title));
    }

    [Fact]
    public void Password_GoesToTheSecretStoreOnly()
    {
        var source = new WakeSettingsSource(_store, _store);

        source.SetPassword("tower", " 01:23:45:67:89:ab ");

        Assert.True(source.For("tower").HasPassword);
        Assert.Equal("01:23:45:67:89:ab", _store.Secrets["wol/secureon/tower"]);
        Assert.DoesNotContain(_store.Settings.Values, json => json.Contains("45:67", StringComparison.OrdinalIgnoreCase));

        source.SetPassword("tower", null);

        Assert.False(source.For("tower").HasPassword);
        Assert.Empty(_store.Secrets);
    }

    [Fact]
    public void NumbersOutOfBounds_AreBroughtBack()
    {
        _store.Settings["wol"] = """{"Machines":[{"MachineId":"tower","Port":0,"Packets":99,"IntervalMilliseconds":-5,"WaitSeconds":100000},null],"ServerAddressesTaken":true}""";

        var tower = new WakeSettingsSource(_store, _store).For("tower");

        Assert.Equal((9, 10, 0, 900), (tower.Port, tower.Packets, tower.IntervalMilliseconds, tower.WaitSeconds));
    }
}
