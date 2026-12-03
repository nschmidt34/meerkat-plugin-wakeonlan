using Avalonia.Controls;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.ViewModels;
using Meerkat.Plugins.WakeOnLan.Views;

namespace Meerkat.Plugins.WakeOnLan.Settings;

/// <summary>The same machines as on the tab, with their settings only.</summary>
public sealed class WakeSettingsPage(WakeViewModel viewModel) : IWidgetSettingsPage
{
    public Control CreateView() => new WakeSettingsView { DataContext = viewModel };
}
