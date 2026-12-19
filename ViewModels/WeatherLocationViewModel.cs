using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using DigitalDashboard.Models;
using Material.Icons;

namespace DigitalDashboard.ViewModels;

public partial class WeatherLocationViewModel : ViewModelBase
{
    public WeatherLocation Location { get; }
    public string Name => Location.Name;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _temperature = "--";
    [ObservableProperty] private string _description = "Loading weather…";
    [ObservableProperty] private MaterialIconKind _icon = MaterialIconKind.Minus;
    [ObservableProperty] private bool _isDaylight;
    [ObservableProperty] private string _humidity = "–";
    [ObservableProperty] private string _wind = "–";
    [ObservableProperty] private string _uv = "–";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasForecast))]
    private IReadOnlyList<WeatherForecast> _forecast = [];

    public bool HasForecast => Forecast.Count > 0;

    public WeatherLocationViewModel(WeatherLocation location) => Location = location;

    public void Update(Weather weather)
    {
        ArgumentNullException.ThrowIfNull(weather);

        Temperature = $"{weather.Temperature:0}";
        Description = weather.Description + (weather.High is double high ? $" · High {high:0}°" : "");
        Icon = weather.Icon;
        IsDaylight = weather.IsDaylight;
        Humidity = weather.Humidity is double humidity ? $"{humidity:0}%" : "–";
        string[] directions = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        string direction = weather.WindDirection is double degrees
            ? " " + directions[(int)Math.Round(degrees / 45) % 8] : "";
        Wind = weather.WindSpeed is double speed ? $"{speed:0} mph{direction}" : "–";
        Uv = weather.UvIndex is double uv ? $"{uv:0.#}" : "–";
        Forecast = weather.Forecast;
    }

    public void SetUnavailable()
    {
        Temperature = "--";
        Description = "Weather unavailable";
        Icon = MaterialIconKind.Minus;
        IsDaylight = false;
        Humidity = Wind = Uv = "–";
        Forecast = [];
    }
}
