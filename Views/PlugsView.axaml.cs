using Avalonia.Controls;

namespace DigitalDashboard.Views;

public partial class PlugsView : UserControl
{
    public PlugsView()
    {
        InitializeComponent();
        PlugsScroller.EnableMouseDragScrolling();
    }
}
