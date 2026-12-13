using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DigitalDashboard.Views;

public partial class ClockView : UserControl
{
    public ClockView()
    {
        InitializeComponent();
        WeatherScroller.EnableMouseDragScrolling();
        EventsScroller.EnableMouseDragScrolling();
        PlugsScroller.EnableMouseDragScrolling();
        LightsScroller.EnableMouseDragScrolling();
    }

    private void Navigate(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string section }) return;

        OverviewPanel.IsVisible = section == "Overview";
        PlugsPanel.IsVisible = section == "Plugs";
        MediaPanel.IsVisible = section == "Media";
        FitnessPanel.IsVisible = section == "Fitness";
        FeaturePanel.IsVisible = !OverviewPanel.IsVisible && !PlugsPanel.IsVisible && !MediaPanel.IsVisible && !FitnessPanel.IsVisible;
        FeatureTitle.Text = section;
        FeatureDescription.Text = section switch
        {
            "Climate" => "Your thermostat and climate controls will appear here once connected.",
            "Security" => "Your door locks and security devices will appear here once connected.",
            _ => string.Empty
        };

        foreach (var control in this.GetVisualDescendants())
        {
            if (control is Button button && button.Classes.Contains("nav"))
                button.Classes.Set("active", Equals(button.Tag, section));
        }
    }
}
