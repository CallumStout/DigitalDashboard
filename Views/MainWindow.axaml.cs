using System.Linq;
using Avalonia.Controls;

namespace DigitalDashboard.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    internal void ApplyPreviewArguments(string[]? args)
    {
        string? preview = args?.LastOrDefault(arg => arg is "--preview" or "--preview=800x480" or "--preview=1024x600");
        if (preview is null)
        {
            return;
        }

        bool smallerDisplay = preview == "--preview=800x480";
        Width = smallerDisplay ? 800 : 1024;
        Height = smallerDisplay ? 480 : 600;
        Title = $"Digital Dashboard · {Width:0}×{Height:0} preview";
        WindowState = WindowState.Normal;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        CanResize = false;
    }
}
