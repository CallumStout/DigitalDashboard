using System;
using System.IO;
using System.Text.Json;
using DigitalDashboard.Models;

namespace DigitalDashboard.Configuration;

internal static class SettingsLoader
{
    internal static string LoadSpotifyClientId()
    {
        string settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DigitalDashboard",
            "spotify-settings.json");

        using var settings = JsonDocument.Parse(File.ReadAllText(settingsPath));

        return settings.RootElement.GetProperty("ClientId").GetString()
            ?? throw new InvalidDataException("Spotify Client ID is missing.");
    }

    internal static AppSettings LoadSettings()
    {
        string settingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

        if (!File.Exists(settingsPath))
        {
            var emptySettings = new AppSettings
            {
                WeatherLocations = []
            };

            File.WriteAllText(settingsPath, JsonSerializer.Serialize(emptySettings,
                new JsonSerializerOptions { WriteIndented = true }));
        }

        return Parse(File.ReadAllText(settingsPath));
    }

    internal static AppSettings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json);

        if (settings?.WeatherLocations == null)
        {
            throw new InvalidDataException("appsettings.json must contain a WeatherLocations list.");
        }

        foreach (var location in settings.WeatherLocations)
        {
            if (location == null || string.IsNullOrWhiteSpace(location.Name)
                || !double.IsFinite(location.Latitude) || location.Latitude < -90 || location.Latitude > 90
                || !double.IsFinite(location.Longitude) || location.Longitude < -180 || location.Longitude > 180)
            {
                throw new InvalidDataException("Each weather location needs a name and valid coordinates in appsettings.json.");
            }
        }

        ValidateBridge(settings.TapoBaseAddress, nameof(settings.TapoBaseAddress));
        ValidateBridge(settings.GarminBaseAddress, nameof(settings.GarminBaseAddress));
        return settings;
    }

    private static void ValidateBridge(string address, string name)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || !address.EndsWith('/')
            || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidDataException($"{name} must be an HTTP or HTTPS base address ending in /.");
        }
    }
}
