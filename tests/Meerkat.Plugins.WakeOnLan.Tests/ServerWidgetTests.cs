using Avalonia.Controls;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Ssh;
using Meerkat.Widgets.Server.Monitoring;
using Meerkat.Widgets.Server.Settings;
using Meerkat.Widgets.Server.ViewModels;
using Meerkat.Widgets.Server.Views;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>The Server widget with what this plugin offers for its machines, handed over as the shell does it.</summary>
public class ServerWidgetTests
{
    [Fact]
    public Task MachineThatIsOff_HasAWakeButtonOnItsCard() => Headless.Run(async () =>
    {
        var (setup, server, window) = await ShowAsync();
        var host = server.Hosts.Single();
        Assert.Empty(Buttons(window));

        await server.CheckAsync(host, CancellationToken.None);
        Headless.Settle();

        var wake = Assert.Single(Buttons(window));
        Assert.Equal("Wake", wake.Content);
        Assert.Equal(["Wake"], host.Menu.Select(entry => entry.Title));

        window.Click(wake);

        Assert.Equal(3, setup.Sender.Sent.Count);
        Assert.Equal("192.168.1.255:9", setup.Sender.Sent[0].Destination.ToString());
        Assert.Equal("Wake-on-LAN packet sent to 192.168.1.255.", window.Classed<TextBlock>("noticeText").Text);
        Assert.NotNull(setup.Service.JobFor("tower"));
        await server.StopAsync();
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task ActionSearch_OffersToWakeAServer() => Headless.Run(async () =>
    {
        var (setup, server, _) = await ShowAsync();
        await server.CheckAsync(server.Hosts.Single(), CancellationToken.None);

        var action = server.Actions.Single(candidate => candidate.Title == "Wake server");
        var target = Assert.Single(Assert.Single(action.Targets!()).Targets);
        Assert.Equal(("tower", "off"), (target.Title, target.Hint));

        var result = await action.Run(target, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(3, setup.Sender.Sent.Count);
        await server.StopAsync();
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task AddressesInTheSectionOfTheServerWidget_BringTheButtonWithoutEnteringAnything() => Headless.Run(async () =>
    {
        var (setup, server, window) = await ShowAsync();

        // The settings of the Server widget are as they were: nothing was moved out of them.
        var kept = setup.Store.Load<AddressedServerSettings>("server").Machines.Single();
        Assert.Equal(("aa:bb:cc:dd:ee:ff", "192.168.1.255", true), (kept.MacAddress, kept.BroadcastAddress, kept.MayBeOff));
        Assert.Equal(MacSource.Server, setup.Stored().MacFrom);
        await server.StopAsync();
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    private static List<Button> Buttons(Window window) =>
        [.. window.All<Button>().Where(button => button.Classes.Contains("offlineAction") && button.IsEffectivelyVisible)];

    private static async Task<(Setup Setup, ServerWidgetViewModel Server, Window Window)> ShowAsync()
    {
        // Nothing is known to the plugin yet; the addresses lie in the section of the Server widget.
        var setup = new Setup(arrange: store =>
        {
            store.Settings.Remove("wol");
            store.Save("server", new AddressedServerSettings
            {
                Machines = [new() { MachineId = "tower", MayBeOff = true, MacAddress = "aa:bb:cc:dd:ee:ff", BroadcastAddress = "192.168.1.255" }],
            });
        });

        // Not shown, so that nothing is checked unless a test does.
        setup.Overlay.Set(isVisible: false, isPanelOpen: false);
        var server = new ServerWidgetViewModel(
            new SilentProbe(),
            new ServerSettingsSource(setup.Store, setup.Machines),
            setup.Overlay,
            setup.Overlay,
            TimeProvider.System,
            machineActions: new Offers(setup.Widget));
        server.Start();

        // As in the application: the plugin starts after the widgets that came with it.
        await setup.Widget.StartAsync(CancellationToken.None);
        return (setup, server, Headless.Show(new ServerWidgetView { DataContext = server }));
    }

    internal sealed class Offers : IWidgetMachineActions
    {
        private readonly IOverlayWidget _widget;

        public Offers(IOverlayWidget widget)
        {
            _widget = widget;
            widget.StatusChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? Changed;

        public IReadOnlyList<WidgetMachineActionOffer> For(WidgetMachine machine) =>
            [.. _widget.GetMachineActions(machine).Select(action => new WidgetMachineActionOffer(_widget.Id, action))];
    }

    // A section of the Server widget with address fields, which the plugin copies; the Server widget has none.
    private sealed class AddressedServerSettings
    {
        public List<AddressedMachine> Machines { get; set; } = [];
    }

    private sealed class AddressedMachine
    {
        public string MachineId { get; set; } = "";

        public bool MayBeOff { get; set; }

        public string? MacAddress { get; set; }

        public string? BroadcastAddress { get; set; }
    }

    private sealed class SilentProbe : IServerProbe
    {
        public Task<HostSnapshot> ProbeAsync(ServerHost host, HostKeyPolicy policy, CancellationToken cancellationToken, string? password = null) =>
            Task.FromException<HostSnapshot>(new ProbeException(ProbeFailureKind.Unreachable, "SSH timeout") { IsNoAnswer = true });

        public Task<HostSnapshot> TrustHostKeyAsync(ServerHost host, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void OpenTerminal(ServerHost host) => throw new NotSupportedException();
    }
}
