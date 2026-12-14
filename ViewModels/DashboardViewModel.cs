using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DigitalDashboard.ViewModels;

public enum DashboardSection { Overview, Media, Fitness, Climate, Plugs, Security }

public sealed partial class DashboardViewModel(
    ClockViewModel clock, WeatherViewModel weather, CalendarViewModel calendar,
    SmartDevicesViewModel devices, SpotifyViewModel spotify, FitnessViewModel fitness) : ViewModelBase
{
    public ClockViewModel Clock { get; } = clock;
    public WeatherViewModel Weather { get; } = weather;
    public CalendarViewModel Calendar { get; } = calendar;
    public SmartDevicesViewModel Devices { get; } = devices;
    public SpotifyViewModel Spotify { get; } = spotify;
    public FitnessViewModel Fitness { get; } = fitness;

    [ObservableProperty]
    private bool _isNightMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverview))]
    [NotifyPropertyChangedFor(nameof(IsMedia))]
    [NotifyPropertyChangedFor(nameof(IsFitness))]
    [NotifyPropertyChangedFor(nameof(IsClimate))]
    [NotifyPropertyChangedFor(nameof(IsPlugs))]
    [NotifyPropertyChangedFor(nameof(IsSecurity))]
    [NotifyPropertyChangedFor(nameof(IsPlaceholder))]
    [NotifyPropertyChangedFor(nameof(FeatureDescription))]
    private DashboardSection _selectedSection = DashboardSection.Overview;

    public bool IsOverview => SelectedSection == DashboardSection.Overview;
    public bool IsMedia => SelectedSection == DashboardSection.Media;
    public bool IsFitness => SelectedSection == DashboardSection.Fitness;
    public bool IsClimate => SelectedSection == DashboardSection.Climate;
    public bool IsPlugs => SelectedSection == DashboardSection.Plugs;
    public bool IsSecurity => SelectedSection == DashboardSection.Security;
    public bool IsPlaceholder => IsClimate || IsSecurity;

    public string FeatureDescription => SelectedSection switch
    {
        DashboardSection.Climate => "Your thermostat and climate controls will appear here once connected.",
        DashboardSection.Security => "Your door locks and security devices will appear here once connected.",
        _ => string.Empty
    };

    [RelayCommand]
    private void Navigate(DashboardSection section) => SelectedSection = section;
}
