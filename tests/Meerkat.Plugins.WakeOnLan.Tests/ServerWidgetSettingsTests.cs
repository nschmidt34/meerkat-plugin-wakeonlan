using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Widgets.Server.Settings;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>Built with -p:ServerWidgetTests=true only, see the project file.</summary>
public partial class SettingsTests
{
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
}
