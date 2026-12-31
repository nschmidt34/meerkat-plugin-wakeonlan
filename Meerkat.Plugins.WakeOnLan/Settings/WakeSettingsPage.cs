using Avalonia.Controls;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.ViewModels;
using Meerkat.Plugins.WakeOnLan.Views;

namespace Meerkat.Plugins.WakeOnLan.Settings;

/// <summary>The same machines as on the tab, with their settings only.</summary>
#pragma warning disable CS0618 // Meerkat still shows such a page; moving to IOverlayWidget.Settings is open.
public sealed class WakeSettingsPage(WakeViewModel viewModel) : IWidgetSettingsPage
#pragma warning restore CS0618
{
    public Control CreateView() => new WakeSettingsView { DataContext = viewModel };
}
