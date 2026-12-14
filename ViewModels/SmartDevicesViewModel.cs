using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using DigitalDashboard.Services;

namespace DigitalDashboard.ViewModels;

public sealed partial class SmartDevicesViewModel : ViewModelBase, IDisposable
{
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly RefreshScheduler _scheduler;
    private bool _isDisposed;
    private readonly ISmartDeviceService _smartDeviceService;
    private readonly HashSet<SmartDeviceViewModel> _trackedDevices = [];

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

    public SmartDevicesViewModel(ISmartDeviceService smartDeviceService, INetworkMonitor network)
    {
        _smartDeviceService = smartDeviceService;
        SmartDevices.CollectionChanged += OnDevicesChanged;
        _scheduler = new RefreshScheduler(network, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30), LoadDevicesAsync);
        _ = RefreshDevicesCommand.ExecuteAsync(null);
    }

    public IAsyncRelayCommand RefreshDevicesCommand => _scheduler.RefreshCommand;

    private async Task<bool> LoadDevicesAsync(RefreshReason reason)
    {
        if (reason == RefreshReason.Manual)
        {
            _deviceLoadStatus = "Loading devices…";
            OnPropertyChanged(nameof(PlugAvailability));
        }
        try
        {
            foreach (var device in SmartDevices)
            {
                device.BeginListRefresh();
            }

            var devices = await _smartDeviceService.GetDevicesAsync(_cancellationTokenSource.Token);

            if (_isDisposed)
            {
                return false;
            }

            foreach (var device in SmartDevices.Where(d => d.CanApplyListResult && !devices.Any(m => m.Id == d.Id)).ToArray())
            {
                SmartDevices.Remove(device);
            }

            foreach (var model in devices)
            {
                var existing = SmartDevices.FirstOrDefault(d => d.Id == model.Id);

                if (existing == null)
                {
                    SmartDevices.Add(new SmartDeviceViewModel(model, _smartDeviceService));
                }
                else if (existing.CanApplyListResult)
                {
                    existing.UpdateState(model);
                }
            }
            _deviceLoadStatus = null;

            return true;
        }
        catch (OperationCanceledException) when (_isDisposed)
        {
            return false;
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Unable to load smart devices: {exception.Message}");

            if (!_isDisposed)
            {
                _deviceLoadStatus = "Devices unavailable · Retrying automatically";
            }
            return false;
        }
        finally
        {
            if (!_isDisposed)
            {
                OnPropertyChanged(nameof(PlugAvailability));
                UpdateOverviewLights(refreshCompleted: true);
            }
        }
    }

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var device in _trackedDevices.Where(d => !SmartDevices.Contains(d)).ToArray())
        {
            device.PropertyChanged -= OnPlugChanged;
            device.Dispose();
            _trackedDevices.Remove(device);
        }

        foreach (var device in SmartDevices)
        {
            if (_trackedDevices.Add(device))
            {
                device.PropertyChanged += OnPlugChanged;
            }
        }

        OnPropertyChanged(nameof(HasNoSmartPlugs));
        OnPropertyChanged(nameof(PlugSummary));
        OnPropertyChanged(nameof(PlugAvailability));
        UpdateOverviewLights();
    }

    private void UpdateOverviewLights(bool refreshCompleted = false)
    {
        if (_isDisposed || (_scheduler.IsRunning && !refreshCompleted))
        {
            return;
        }

        foreach (var light in OverviewLights.Where(light => !light.IsLight || !SmartDevices.Contains(light)).ToArray())
        {
            OverviewLights.Remove(light);
        }

        foreach (var device in SmartDevices.Where(device => device.IsLight))
        {
            if (!OverviewLights.Contains(device))
            {
                OverviewLights.Add(device);
            }
        }

        OnPropertyChanged(nameof(HasOverviewLights));
        OnPropertyChanged(nameof(OverviewLightColumns));
    }

    private void OnPlugChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SmartDeviceViewModel.Capabilities))
        {
            UpdateOverviewLights();
        }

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
        _scheduler.Dispose();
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
