using Avalonia.Controls;
using Meerkat.Abstractions;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>Meerkat loads a plugin on every system it runs on; this one says there that it needs Linux.</summary>
public class OtherSystemTests
{
    [Fact]
    public Task OnAnotherSystem_SaysItNeedsLinux_AndOffersNothing() => Headless.Run(async () =>
    {
        var setup = new Setup(isLinux: false);
        IOverlayWidget widget = setup.Widget;

        await widget.StartAsync(CancellationToken.None);

        Assert.Equal(("needs Linux", WidgetSeverity.Warning), (widget.Status!.Summary, widget.Status.Severity));
        Assert.Contains("Linux only", Assert.IsType<TextBlock>(widget.View).Text, StringComparison.Ordinal);
        Assert.Null(widget.HeaderView);
        Assert.Null(widget.SettingsPage);
        Assert.Empty(widget.Actions);
        Assert.Empty(widget.Hotkeys);
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("tower", "tower", IsOnline: false)));
        Assert.Empty(setup.Sender.Sent);
        await widget.StopAsync(CancellationToken.None);
    });
}
