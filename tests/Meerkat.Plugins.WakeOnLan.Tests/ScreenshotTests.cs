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

/// <summary>
/// Pictures of the tab, its settings and the Server cards on made-up machines, written to the folder
/// MEERKAT_SCREENSHOTS names. Without that variable nothing is drawn.
/// </summary>
public class ScreenshotTests
{
    private const double PanelWidth = 592;

    private static string? Folder => Environment.GetEnvironmentVariable("MEERKAT_SCREENSHOTS");

    [Fact]
    public Task Draw() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);

        // The tab: one machine being waited for, one read from itself, one without an address yet.
        var setup = await DemoAsync();
        await setup.Service.WakeAsync("tower", CancellationToken.None);
        setup.Clock.Advance(TimeSpan.FromSeconds(42), Headless.Settle);
        var tab = Panel(setup.Widget.HeaderView, setup.Widget.View);
        Save("tab", tab);

        // The settings of one machine, with what the check had to say.
        setup.Ssh.Respond = (_, _) => FakeSsh.Answer(0, "dev=enp3s0\nwakeup=enabled\nnm=magic\n");
        var card = tab.All<MachineCardView>().ElementAt(1);
        card.Classed<ToggleButton>("configure").IsChecked = true;
        await setup.ViewModel.Machines[1].CheckCommand.ExecuteAsync(null);
        Save("tab-configure", tab);
        tab.Close();

        // The settings window, with a relay and a SecureOn password.
        var other = await DemoAsync();
        other.Tower.PasswordText = "02:00:5e:10:00:ff";
        other.Tower.Relay = other.Tower.Relays.Single(choice => choice.Id == "relay");
        other.Tower.DismissNoteCommand.Execute(null);
        var settings = Window(other.Widget.SettingsPage.CreateView(), 640);
        settings.All<MachineCardView>().First().Classed<ToggleButton>("configure").IsChecked = true;
        Save("settings", settings);
        settings.Close();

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

    [Fact]
    public Task DrawGroups() => Headless.Run(async () =>
    {
        if (Folder is null)
        {
            return;
        }

        Directory.CreateDirectory(Folder);

        // The tab after "Wake all": one machine answered, the others are still waited for.
        var setup = await DemoLabAsync();
        setup.Ssh.Respond = (target, _) => target.Address.StartsWith("pi.", StringComparison.Ordinal) ? FakeSsh.Answer(0) : FakeSsh.NoAnswer;
        await setup.Power.WakeAllAsync(Lab.Id);
        setup.Clock.Advance(TimeSpan.FromSeconds(23), Headless.Settle);
        var tab = Panel(setup.Widget.HeaderView, setup.Widget.View);
        Save("tab-group-woken", tab);

        // The question, with what the check wrote.
        var shutdown = setup.ViewModel.Groups[0].Shutdown;
        shutdown.Ask();
        setup.Programs.Started[^1].Finish(0, "pi: reachable\nnas: reachable, a backup job is running\ntower: reachable");
        Save("tab-shutdown-question", tab);

        shutdown.ConfirmCommand.Execute(null);
        setup.Clock.Advance(TimeSpan.FromSeconds(48), Headless.Settle);
        Save("tab-shutdown-running", tab);

        setup.Programs.Started[^1].Finish(1, "pi: off\ntower: off\nnas: still reachable after 60 s");
        Save("tab-shutdown-failed", tab);

        shutdown.Ask();
        setup.Programs.Started[^1].Finish(0, "pi: off\ntower: off\nnas: reachable");
        shutdown.ConfirmCommand.Execute(null);
        setup.Clock.Advance(TimeSpan.FromSeconds(31), Headless.Settle);
        setup.Programs.Started[^1].Finish(0, "pi: off\ntower: off\nnas: off");
        Save("tab-shutdown-done", tab);

        // One machine alone.
        shutdown.Run.DismissCommand.Execute(null);
        setup.ViewModel.Machines.Single(machine => machine.Id == "nas").Shutdown.Ask();
        Save("tab-machine-question", tab);
        tab.Close();

        // The settings: the group, and the shutdown program of one machine.
        var other = await DemoLabAsync();
        var settings = Window(other.Widget.SettingsPage.CreateView(), 640);
        Save("settings-groups", settings);
        settings.All<MachineCardView>().Single(card => ((WakeMachineViewModel)card.DataContext!).Id == "nas")
            .Classed<ToggleButton>("configure").IsChecked = true;
        Save("settings-groups-machine", settings);
        settings.Close();
    });

    private static async Task<Setup> DemoLabAsync()
    {
        var setup = await DemoAsync();
        setup.Widget.ViewModel.NewGroupName = string.Empty;
        var settings = setup.Store.Load<WakeSettings>("wol");
        settings.Machines.Single(entry => entry.MachineId == "nas").ShutdownProgram = new() { Program = "~/bin/lab-down", Arguments = ["nas"] };
        settings.Machines.Add(new() { MachineId = "relay", MacAddress = "02:00:5e:10:00:03" });
        settings.Groups.Add(new()
        {
            Id = Lab.Id,
            Name = "Lab",
            MachineIds = ["relay", "nas", "tower"],
            ShutdownProgram = new() { Program = "~/bin/lab-down" },
            CheckProgram = new() { Program = "~/bin/lab-down", Arguments = ["--check"] },
            ShutdownHotkey = "Ctrl+Alt+Shift+Q",
        });
        setup.Store.Save("wol", settings);
        setup.Store.Reload();
        return setup;
    }

    private static async Task<Setup> DemoAsync()
    {
        var setup = new Setup("02:00:5e:10:00:01", arrange: store =>
        {
            var settings = store.Load<WakeSettings>("wol");
            settings.Machines.Add(new() { MachineId = "nas", MacAddress = "02:00:5e:10:00:02", MacFrom = MacSource.Machine, BroadcastAddress = "192.168.1.255" });
            store.Save("wol", settings);
        });
        setup.Machines.Save(new SshMachine { Id = "tower", Name = "tower", Address = "tower.example.internal", User = "meerkat" });
        setup.Machines.Save(new SshMachine { Id = "nas", Name = "nas", Address = "192.168.1.20", User = "meerkat" });
        setup.Machines.Remove("relay");
        setup.Machines.Save(new SshMachine { Id = "relay", Name = "pi", Address = "pi.example.internal", User = "meerkat" });
        await setup.Widget.StartAsync(CancellationToken.None);
        return setup;
    }

    private static Window Panel(Control header, Control view) =>
        Window(new StackPanel { Spacing = 10, Children = { header, view } }, PanelWidth);

    private static Window Window(Control content, double width)
    {
        var window = new Window
        {
            Content = new Border { Padding = new Thickness(12), Child = content },
            Width = width + 24,
            SizeToContent = SizeToContent.Height,
        };
        window[!TemplatedControl.BackgroundProperty] = window.GetResourceObservable("Overlay.SurfaceSolid").ToBinding();
        window.Show();
        Headless.Settle();
        return window;
    }

    private static void Save(string name, Window window)
    {
        Headless.Settle();
        window.UpdateLayout();
        Headless.Settle();
        var size = window.Bounds.Size;
        using var picture = new RenderTargetBitmap(new PixelSize((int)(size.Width * 2), (int)(size.Height * 2)), new Vector(192, 192));
        picture.Render(window);
        picture.Save(Path.Combine(Folder!, name + ".png"), new PngBitmapEncoderOptions());
    }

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
