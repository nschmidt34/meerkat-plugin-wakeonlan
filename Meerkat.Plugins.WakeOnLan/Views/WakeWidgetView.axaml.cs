using Avalonia;
using Avalonia.Controls;
using Meerkat.Plugins.WakeOnLan.ViewModels;

namespace Meerkat.Plugins.WakeOnLan.Views;

public partial class WakeWidgetView : UserControl
{
    public WakeWidgetView() => InitializeComponent();

    // The panel only holds the page of the chosen tab, which tells the widget whether anybody can see it.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as WakeViewModel)?.SetAttached(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        (DataContext as WakeViewModel)?.SetAttached(false);
    }
}
