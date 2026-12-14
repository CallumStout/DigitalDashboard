using Avalonia.Controls;

namespace DigitalDashboard.Views;

public partial class WeatherView : UserControl
{
    public WeatherView()
    {
        InitializeComponent();
        WeatherScroller.EnableMouseDragScrolling();
    }
}
