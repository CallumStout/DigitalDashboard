using Avalonia.Controls;

namespace DigitalDashboard.Views;

public partial class CalendarView : UserControl
{
    public CalendarView()
    {
        InitializeComponent();
        EventsScroller.EnableMouseDragScrolling();
    }
}
