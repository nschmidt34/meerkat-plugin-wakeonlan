using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Widgets.Server.Settings;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>Built with -p:ServerWidgetTests=true only, see the project file.</summary>
public partial class SettingsTests
{
    [Fact]
    public void WhatWasTakenOver_IsTheirsNoMore_WhenTheServerWidgetStoresItsSettings()
    {
        _store.Settings["server"] = ServerSection.Replace(",\n  null", string.Empty, StringComparison.Ordinal);
        Assert.Equal("aa:bb:cc:dd:ee:ff", new WakeSettingsSource(_store, _store).For("tower").MacAddress);

        // The Server widget does not know the addresses any more, so it leaves them out when it stores its settings.
        var server = new ServerSettingsSource(_store);
        server.Current.Refresh = RefreshRate.Economical;
        server.Save();

        Assert.DoesNotContain("aa:bb:cc:dd:ee:ff", _store.Settings["server"], StringComparison.Ordinal);
        var kept = _store.Load<ServerWidgetSettings>("server").Machines[0];
        Assert.Equal((true, "docker"), (kept.MayBeOff, kept.Services.Single()));
        var tower = new WakeSettingsSource(_store, _store).For("tower");
        Assert.Equal(("aa:bb:cc:dd:ee:ff", "192.168.1.255"), (tower.MacAddress, tower.BroadcastAddress));
    }
}
