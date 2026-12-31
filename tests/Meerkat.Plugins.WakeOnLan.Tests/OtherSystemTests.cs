using Avalonia.Controls;
using Meerkat.Abstractions;

namespace Meerkat.Plugins.WakeOnLan.Tests;

/// <summary>Meerkat loads a plugin on every system it runs on; this one says there that it needs Linux or Windows.</summary>
public class OtherSystemTests
{
    [Fact]
    public Task OnAnotherSystem_SaysItNeedsLinuxOrWindows_AndOffersNothing() => Headless.Run(async () =>
    {
        var setup = new Setup(isSupported: false);
        IOverlayWidget widget = setup.Widget;

        await widget.StartAsync(CancellationToken.None);

        Assert.Equal(("needs Linux or Windows", WidgetSeverity.Warning), (widget.Status!.Summary, widget.Status.Severity));
        Assert.Contains("Linux and Windows only", Assert.IsType<TextBlock>(widget.View).Text, StringComparison.Ordinal);
        Assert.Null(widget.HeaderView);
#pragma warning disable CS0618 // The old kind of settings page, which this plugin still returns.
        Assert.Null(widget.SettingsPage);
#pragma warning restore CS0618
        Assert.Empty(widget.Actions);
        Assert.Empty(widget.Hotkeys);
        Assert.Empty(setup.App.For(new WidgetMachine("tower", "tower", IsOnline: false)));
        Assert.Empty(setup.Sender.Sent);
        await widget.StopAsync(CancellationToken.None);
    });
}
