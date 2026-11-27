using Avalonia.Controls;
using System.Linq;

namespace DigitalDashboard.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    internal void ApplyPreviewArguments(string[]? args)
    {
        var preview = args?.LastOrDefault(arg => arg is "--preview" or "--preview=800x480" or "--preview=1024x600");
        if (preview is null)
            return;

        var largerDisplay = preview == "--preview=1024x600";
        Width = largerDisplay ? 1024 : 800;
        Height = largerDisplay ? 600 : 480;
        Title = $"Digital Dashboard · {Width:0}×{Height:0} preview";
        WindowState = WindowState.Normal;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        CanResize = false;
    }
}
