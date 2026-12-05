using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.ViewModels;
using Meerkat.Plugins.WakeOnLan.Views;
using Meerkat.Ssh;
using Meerkat.Widgets.Server.Monitoring;
using Meerkat.Widgets.Server.Settings;
using Meerkat.Widgets.Server.ViewModels;
using Meerkat.Widgets.Server.Views;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>Built with -p:ServerWidgetTests=true only, see the project file.</summary>
public partial class ScreenshotTests
{
    [Fact]
    public Task DrawServerCards() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);

        // The Server tab: the button on the cards of machines that are off, from this plugin.
        var server = await DemoAsync();
        server.Store.Save("server", new ServerWidgetSettings
        {
            Machines =
            [
                new() { MachineId = "tower", MayBeOff = true },
                new() { MachineId = "nas", MayBeOff = true },
                new() { MachineId = "relay" },
            ],
        });
        server.Overlay.Set(isVisible: false, isPanelOpen: false);
        var widget = new ServerWidgetViewModel(
            new DemoProbe(), new ServerSettingsSource(server.Store, server.Machines), server.Overlay, server.Overlay, server.Clock,
            machineActions: new ServerWidgetTests.Offers(server.Widget));
        widget.Start();
        foreach (var host in widget.Hosts.ToList())
        {
            await widget.CheckAsync(host, CancellationToken.None);
        }

        var cards = Panel(new ServerHeaderView { DataContext = widget }, new ServerWidgetView { DataContext = widget });
        Save("server-cards", cards);
        cards.All<Button>().First(button => button.Classes.Contains("offlineAction") && button.IsEffectivelyVisible).Command!.Execute(null);
        Save("server-cards-woken", cards);
        cards.Close();
        await widget.StopAsync();
    });

    private sealed class DemoProbe : IServerProbe
    {
        public Task<HostSnapshot> ProbeAsync(ServerHost host, HostKeyPolicy policy, CancellationToken cancellationToken, string? password = null) =>
            host.Name == "pi"
                ? Task.FromResult(new HostSnapshot(
                    "Debian GNU/Linux 13", TimeSpan.FromDays(12), 0.2, 0.2, 0.1, 4, new CpuTimes(1000, 900),
                    4L << 30, 3L << 30, 64_000_000_000, 21_000_000_000, [], TimeSpan.FromMilliseconds(12)))
                : Task.FromException<HostSnapshot>(new ProbeException(ProbeFailureKind.Unreachable, "SSH timeout") { IsNoAnswer = true });

        public Task<HostSnapshot> TrustHostKeyAsync(ServerHost host, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void OpenTerminal(ServerHost host) => throw new NotSupportedException();
    }
}
