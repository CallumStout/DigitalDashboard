using Avalonia.Controls;

namespace DigitalDashboard.Views;

public partial class FitnessView : UserControl
{
    public FitnessView()
    {
        InitializeComponent();
        ActivitiesScroller.EnableMouseDragScrolling();
    }
}
