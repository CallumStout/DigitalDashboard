using Avalonia.Controls;

namespace DigitalDashboard.Views;

public partial class LightsView : UserControl
{
    public LightsView()
    {
        InitializeComponent();
        LightsScroller.EnableMouseDragScrolling();
    }
}
