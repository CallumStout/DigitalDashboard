using System;
using System.Net.NetworkInformation;
using Avalonia.Threading;

namespace DigitalDashboard.Services;

public interface INetworkMonitor
{
    event Action? NetworkRestored;
}

internal sealed class NetworkMonitor : INetworkMonitor, IDisposable
{
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _disposed;
    public event Action? NetworkRestored;

    public NetworkMonitor()
    {
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();

            if (!_disposed && NetworkInterface.GetIsNetworkAvailable())
            {
                NetworkRestored?.Invoke();
            }
        };
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
    }

    private void OnNetworkChanged(object? sender, EventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _debounce.Stop();
            _debounce.Start();
        });
    }

    public void Dispose()
    {
        _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _debounce.Stop();
    }
}
