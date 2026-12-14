using System.Collections.Generic;

namespace DigitalDashboard.Models;

public class AppSettings
{
    public string TapoBaseAddress { get; init; } = "http://127.0.0.1:8765/";
    public string GarminBaseAddress { get; init; } = "http://127.0.0.1:8766/";
    public required List<WeatherLocation> WeatherLocations { get; init; }
}
