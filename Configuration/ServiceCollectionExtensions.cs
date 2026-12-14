using System;
using System.Net.Http;
using DigitalDashboard.Models;
using DigitalDashboard.Services;
using DigitalDashboard.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalDashboard.Configuration;

internal static class ServiceCollectionExtensions
{
    internal static IServiceCollection AddDashboardServices(this IServiceCollection services, AppSettings settings)
    {
        services.AddSingleton(settings);

        // Register our services
        services.AddSingleton<IClockService, ClockService>();
        services.AddSingleton(_ => new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        });
        services.AddSingleton<IWeatherService, WeatherService>();
        services.AddSingleton<ICalendarService, GoogleCalendarService>();
        services.AddHttpClient<ISmartDeviceService, TapoSmartDeviceService>(client =>
        {
            client.BaseAddress = new Uri(settings.TapoBaseAddress);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        services.AddHttpClient<IGarminService, GarminService>(client =>
        {
            client.BaseAddress = new Uri(settings.GarminBaseAddress);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        // Spotify services
        services.AddSingleton<SpotifyAuthenticationService>(_ =>
            new SpotifyAuthenticationService(SettingsLoader.LoadSpotifyClientId()));

        services.AddSingleton<ISpotifyService, SpotifyService>();

        services.AddSingleton<SpotifyArtworkService>();
        services.AddSingleton<INetworkMonitor, NetworkMonitor>();
        return services;
    }

    internal static IServiceCollection AddDashboardViewModels(this IServiceCollection services)
    {
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<ClockViewModel>();
        services.AddSingleton<WeatherViewModel>();
        services.AddSingleton<CalendarViewModel>();
        services.AddSingleton<SmartDevicesViewModel>();
        services.AddSingleton<SpotifyViewModel>();
        services.AddSingleton<SpotifyLibraryViewModel>();
        services.AddSingleton<FitnessViewModel>();
        return services;
    }
}
