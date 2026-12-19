using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using DigitalDashboard.Models;
using DigitalDashboard.Services;

namespace DigitalDashboard.ViewModels;

public sealed partial class WeatherViewModel : ViewModelBase, IDisposable
{
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly RefreshScheduler _scheduler;
    private bool _isDisposed;
    private readonly IWeatherService _weatherService;
    private readonly HashSet<WeatherLocationViewModel> _failedLocations = [];
    public IReadOnlyList<WeatherLocationViewModel> WeatherLocations { get; }

    public bool HasNoWeatherLocations => WeatherLocations.Count == 0;
    public bool HasMultipleWeatherLocations => WeatherLocations.Count > 1;
    private int _weatherLocationIndex;
    public WeatherLocationViewModel? SelectedWeatherLocation => WeatherLocations.Count == 0 ? null : WeatherLocations[_weatherLocationIndex];
    public string WeatherLocationPosition => WeatherLocations.Count == 0 ? "" : $"{_weatherLocationIndex + 1} / {WeatherLocations.Count}";

    [RelayCommand]
    private void PreviousWeatherLocation() => ChangeWeatherLocation(-1);

    [RelayCommand]
    private void NextWeatherLocation() => ChangeWeatherLocation(1);

    internal WeatherLocationViewModel? GetAdjacentLocation(int offset) =>
        HasMultipleWeatherLocations ? WeatherLocations[GetLocationIndex(offset)] : null;

    private int GetLocationIndex(int offset) =>
        (_weatherLocationIndex + offset + WeatherLocations.Count) % WeatherLocations.Count;

    private void ChangeWeatherLocation(int offset)
    {
        if (WeatherLocations.Count < 2)
        {
            return;
        }

        WeatherLocations[_weatherLocationIndex].IsSelected = false;
        _weatherLocationIndex = GetLocationIndex(offset);
        WeatherLocations[_weatherLocationIndex].IsSelected = true;

        OnPropertyChanged(nameof(SelectedWeatherLocation));
        OnPropertyChanged(nameof(WeatherLocationPosition));
    }

    public WeatherViewModel(IWeatherService weatherService, AppSettings settings, INetworkMonitor network)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _weatherService = weatherService;
        WeatherLocations = settings.WeatherLocations
            .Select((location, index) => new WeatherLocationViewModel(location) { IsSelected = index == 0 })
            .ToArray();
        _scheduler = new RefreshScheduler(network, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30),
            RefreshAsync, preserveFullRefreshInterval: true);
        _scheduler.RequestRefresh();
    }

    internal async Task<bool> RefreshAsync(RefreshReason reason)
    {
        var locations = reason == RefreshReason.Retry ? _failedLocations.ToArray() : WeatherLocations;
        await Task.WhenAll(locations.Select(UpdateLocationWeatherAsync));
        return _failedLocations.Count == 0;
    }

    private async Task UpdateLocationWeatherAsync(WeatherLocationViewModel location)
    {
        try
        {
            var weather = await _weatherService.GetCurrentWeatherAsync(location.Location, _cancellationTokenSource.Token);

            if (!_isDisposed)
            {
                location.Update(weather);
                _failedLocations.Remove(location);
            }
        }
        catch (OperationCanceledException) when (_isDisposed)
        {
        }
        catch (Exception exception) when (exception is HttpRequestException
            or OperationCanceledException or TimeoutException or JsonException or IOException or InvalidDataException)
        {
            Debug.WriteLine($"Unable to update weather for {location.Name}: {exception.Message}");

            if (!_isDisposed)
            {
                location.SetUnavailable();

                if (RefreshScheduler.IsConnectionFailure(exception))
                {
                    _failedLocations.Add(location);
                }
                else
                {
                    _failedLocations.Remove(location);
                }
            }
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _scheduler.Dispose();
        _cancellationTokenSource.Cancel();
        _cancellationTokenSource.Dispose();
    }
}
