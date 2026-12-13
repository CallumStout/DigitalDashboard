using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DigitalDashboard.Models;
using DigitalDashboard.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DigitalDashboard.ViewModels;

public partial class ClockViewModel : ViewModelBase, IDisposable
{
    private readonly IClockService _clockService;
    private readonly IWeatherService _weatherService;
    private readonly ICalendarService _calendarService;
    private readonly ISmartDeviceService _smartDeviceService;
    private readonly HashSet<SmartDeviceViewModel> _trackedDevices = [];
    private readonly DispatcherTimer _calendarTimer;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _weatherTimer;
    private readonly DispatcherTimer _devicesTimer;
    private readonly DispatcherTimer _reconnectTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _retryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly HashSet<WeatherLocationViewModel> _failedLocations = [];
    private bool _calendarNeedsRetry;
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private bool _isUpdatingWeather;
    private bool _isUpdatingCalendar;
    private bool _isUpdatingDevices;
    private bool _isDisposed;

    [ObservableProperty]
    private IReadOnlyList<CalendarEventModel> _calendarEvents = [];

    [ObservableProperty]
    private string _time = string.Empty;

    [ObservableProperty]
    private string _seconds = string.Empty;

    [ObservableProperty]
    private string _date = string.Empty;

    [ObservableProperty]
    private bool _isNightMode;

    public IReadOnlyList<WeatherLocationViewModel> WeatherLocations { get; }

    public ObservableCollection<SmartDeviceViewModel> SmartDevices { get; } = [];

    public ObservableCollection<SmartDeviceViewModel> OverviewLights { get; } = [];

    public bool HasOverviewLights => OverviewLights.Count > 0;
    public int OverviewLightColumns => OverviewLights.Count > 1 ? 2 : 1;
    public bool HasNoSmartPlugs => SmartDevices.Count == 0;
    public string PlugSummary => SmartDevices.Count == 0 ? "No plugs connected" :
        $"{SmartDevices.Count(p => p.HasState && p.IsOn)} on · {SmartDevices.Count(p => p.HasState && !p.IsOn)} off";
    public string PlugAvailability => _deviceLoadStatus ?? (SmartDevices.Count == 0 ? "Your plugs will appear here" :
        $"{SmartDevices.Count} configured · {SmartDevices.Count(p => !p.HasState)} unknown");
    private string? _deviceLoadStatus;

    public SpotifyViewModel Spotify { get; }

    public bool HasNoWeatherLocations => WeatherLocations.Count == 0;
    public bool HasMultipleWeatherLocations => WeatherLocations.Count > 1;
    private int _weatherLocationIndex;
    public WeatherLocationViewModel? SelectedWeatherLocation => WeatherLocations.Count == 0 ? null : WeatherLocations[_weatherLocationIndex];
    public string WeatherLocationPosition => WeatherLocations.Count == 0 ? "" : $"{_weatherLocationIndex + 1} / {WeatherLocations.Count}";

    [RelayCommand]
    private void PreviousWeatherLocation() => ChangeWeatherLocation(-1);

    [RelayCommand]
    private void NextWeatherLocation() => ChangeWeatherLocation(1);

    private void ChangeWeatherLocation(int offset)
    {
        if (WeatherLocations.Count < 2) return;
        _weatherLocationIndex = (_weatherLocationIndex + offset + WeatherLocations.Count) % WeatherLocations.Count;
        OnPropertyChanged(nameof(SelectedWeatherLocation));
        OnPropertyChanged(nameof(WeatherLocationPosition));
    }


    public bool HasNoCalendarEvents => CalendarEvents.Count == 0;

    public ClockViewModel(IClockService clockService, IWeatherService weatherService, AppSettings settings, ICalendarService calendarService, ISmartDeviceService smartDeviceService, SpotifyViewModel spotifyViewModel)
    {
        _clockService = clockService;
        _weatherService = weatherService;
        _calendarService = calendarService;
        _smartDeviceService = smartDeviceService;

        Spotify = spotifyViewModel;

        WeatherLocations = settings.WeatherLocations
            .Select(location => new WeatherLocationViewModel(location))
            .ToArray();

        SmartDevices.CollectionChanged += OnDevicesChanged;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };

        _timer.Tick += (_, _) => UpdateClock();

        UpdateClock();
        _timer.Start();

        _weatherTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(10)
        };

        _weatherTimer.Tick += async (_, _) => await UpdateWeatherAsync();

        _calendarTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(5)
        };

        _calendarTimer.Tick += async (_, _) => await UpdateCalendarAsync();

        _devicesTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(1)
        };
        _devicesTimer.Tick += async (_, _) => await LoadDevicesAsync();

        _reconnectTimer.Tick += (_, _) =>
        {
            _reconnectTimer.Stop();
            if (_isDisposed || !NetworkInterface.GetIsNetworkAvailable()) return;
            _ = UpdateWeatherAsync();
            _ = UpdateCalendarAsync();
            _ = LoadDevicesAsync();
            Spotify.OnNetworkRestored();
        };
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;

        // Internet access can return without a change to the local network interface.
        _retryTimer.Tick += (_, _) =>
        {
            if (_failedLocations.Count > 0) _ = UpdateWeatherAsync(retryOnly: true);
            if (_calendarNeedsRetry) _ = UpdateCalendarAsync();
            Spotify.RetryFailedLibrary();
        };
        _retryTimer.Start();

        _ = UpdateCalendarAsync();
        _calendarTimer.Start();
        _ = UpdateWeatherAsync();
        _weatherTimer.Start();
        _ = RefreshDevicesCommand.ExecuteAsync(null);
        _devicesTimer.Start();
    }

    private void OnNetworkChanged(object? sender, EventArgs args)
    {
        // A single Wi-Fi reconnect can raise several events on worker threads.
        Dispatcher.UIThread.Post(() =>
        {
            if (_isDisposed) return;
            _reconnectTimer.Stop();
            _reconnectTimer.Start();
        });
    }

    private void UpdateClock()
    {
        var now = _clockService.GetCurrentTime();

        Time = now.ToString("HH:mm");
        Seconds = now.ToString("ss");
        Date = now.ToString("dddd, dd MMMM");
    }

    private async Task UpdateWeatherAsync(bool retryOnly = false)
    {
        if (_isUpdatingWeather || _isDisposed)
        {
            return;
        }

        _isUpdatingWeather = true;

        try
        {
            var locations = retryOnly ? _failedLocations.ToArray() : WeatherLocations;
            await Task.WhenAll(locations.Select(UpdateLocationWeatherAsync));
        }
        finally
        {
            _isUpdatingWeather = false;
        }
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
                if (IsConnectionFailure(exception)) _failedLocations.Add(location);
                else _failedLocations.Remove(location);
            }
        }
    }

    private static bool IsConnectionFailure(Exception error) => error.GetBaseException() is
        System.Net.Sockets.SocketException or TimeoutException or HttpIOException
        || error is HttpRequestException { StatusCode: null } or OperationCanceledException;

    private async Task UpdateCalendarAsync()
    {
        if (_isUpdatingCalendar || _isDisposed)
        {
            return;
        }

        _isUpdatingCalendar = true;

        try
        {
            CalendarEvents = await _calendarService.GetUpcomingEventsAsync(
                _cancellationTokenSource.Token);
            _calendarNeedsRetry = false;
        }
        catch (OperationCanceledException) when (_isDisposed)
        {
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Unable to update calendar: {exception.Message}");
            _calendarNeedsRetry = IsConnectionFailure(exception);
        }
        finally
        {
            _isUpdatingCalendar = false;
        }
    }

    partial void OnCalendarEventsChanged(IReadOnlyList<CalendarEventModel> value)
    {
        OnPropertyChanged(nameof(HasNoCalendarEvents));
    }

    [RelayCommand]
    private Task RefreshDevicesAsync() => LoadDevicesAsync(showLoading: true);

    private async Task LoadDevicesAsync(bool showLoading = false)
    {
        if (_isDisposed || _isUpdatingDevices) 
            return;
        
        _isUpdatingDevices = true;
        if (showLoading)
        {
            _deviceLoadStatus = "Loading devices…";
            OnPropertyChanged(nameof(PlugAvailability));
        }
        try
        {
            foreach (var device in SmartDevices) device.BeginListRefresh();
            var devices = await _smartDeviceService.GetDevicesAsync(_cancellationTokenSource.Token);
            
            if (_isDisposed) 
                return;

            // Keep existing view models so their in-flight power commands remain valid.
            foreach (var device in SmartDevices.Where(d => d.CanApplyListResult && !devices.Any(m => m.Id == d.Id)).ToArray())
                SmartDevices.Remove(device);
            
            foreach (var model in devices)
            {
                var existing = SmartDevices.FirstOrDefault(d => d.Id == model.Id);
                if (existing == null)
                    SmartDevices.Add(new SmartDeviceViewModel(model, _smartDeviceService));
                else if (existing.CanApplyListResult)
                    existing.UpdateState(model);
            }
            _deviceLoadStatus = null;
            _devicesTimer.Interval = TimeSpan.FromMinutes(1);
        }
        catch (OperationCanceledException) when (_isDisposed) { }
        catch (Exception exception)
        {
            Debug.WriteLine($"Unable to load smart devices: {exception.Message}");
            
            if (!_isDisposed)
            {
                _deviceLoadStatus = "Devices unavailable · Retrying automatically";
                _devicesTimer.Interval = _retryTimer.Interval;
            }
        }
        finally
        {
            _isUpdatingDevices = false;
            
            if (!_isDisposed)
            {
                OnPropertyChanged(nameof(PlugAvailability));
                UpdateOverviewLights();
            }
        }
    }

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Reconcile subscriptions for additions, removals and Collection.Clear().
        foreach (var device in _trackedDevices.Where(d => !SmartDevices.Contains(d)).ToArray())
        {
            device.PropertyChanged -= OnPlugChanged;
            device.Dispose();
            _trackedDevices.Remove(device);
        }
        
        foreach (var device in SmartDevices)
            if (_trackedDevices.Add(device)) device.PropertyChanged += OnPlugChanged;

        OnPropertyChanged(nameof(HasNoSmartPlugs));
        OnPropertyChanged(nameof(PlugSummary));
        OnPropertyChanged(nameof(PlugAvailability));
        UpdateOverviewLights();
    }

    private void UpdateOverviewLights()
    {
        if (_isUpdatingDevices || _isDisposed) return;
        // Retain known lights through temporary outages that omit capabilities.
        foreach (var light in OverviewLights.Where(light => !SmartDevices.Contains(light)).ToArray())
            OverviewLights.Remove(light);

        foreach (var device in SmartDevices.Where(device => device.SupportsBrightness
            || device.SupportsColour || device.SupportsColourTemperature))
        {
            if (!OverviewLights.Contains(device)) OverviewLights.Add(device);
        }

        OnPropertyChanged(nameof(HasOverviewLights));
        OnPropertyChanged(nameof(OverviewLightColumns));
    }

    private void OnPlugChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SmartDeviceViewModel.Capabilities))
            UpdateOverviewLights();
        
        if (e.PropertyName is nameof(SmartDeviceViewModel.HasState) or nameof(SmartDeviceViewModel.IsOn))
        {
            OnPropertyChanged(nameof(PlugSummary));
            OnPropertyChanged(nameof(PlugAvailability));
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _reconnectTimer.Stop();
        _retryTimer.Stop();
        _timer.Stop();
        _weatherTimer.Stop();
        _calendarTimer.Stop();
        _devicesTimer.Stop();
        SmartDevices.CollectionChanged -= OnDevicesChanged;
        foreach (var plug in _trackedDevices)
        {
            plug.PropertyChanged -= OnPlugChanged;
            plug.Dispose();
        }
        _trackedDevices.Clear();
        _cancellationTokenSource.Cancel();
        _cancellationTokenSource.Dispose();
    }
}
