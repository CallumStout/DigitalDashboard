using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace DigitalDashboard.Services;

internal enum RefreshReason { Scheduled, Retry, Manual }

// One schedule per data source. All refresh requests run on the UI dispatcher.
internal sealed class RefreshScheduler : IDisposable
{
    private readonly DispatcherTimer _timer = new();
    private readonly TimeSpan _interval;
    private readonly TimeSpan _retryInterval;
    private readonly Func<RefreshReason, Task<bool>> _refresh;
    private readonly INetworkMonitor _network;
    private readonly Stopwatch? _sinceFullRefresh;
    private RefreshReason _nextReason;
    private bool _disposed;
    internal TimeSpan NextInterval => _timer.Interval;

    public IAsyncRelayCommand RefreshCommand { get; }
    public bool IsRunning { get; private set; }

    public RefreshScheduler(INetworkMonitor network, TimeSpan interval, TimeSpan retryInterval,
        Func<RefreshReason, Task<bool>> refresh, bool preserveFullRefreshInterval = false)
    {
        if (preserveFullRefreshInterval)
        {
            _sinceFullRefresh = new Stopwatch();
        }

        _network = network;
        _network.NetworkRestored += RequestRefresh;
        _interval = interval;
        _retryInterval = retryInterval;
        _refresh = refresh;
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(RefreshReason.Manual), () => !_disposed && !IsRunning);
        _timer.Tick += (_, _) => _ = RefreshAsync(_nextReason);
    }

    public void RequestRefresh() => _ = RefreshAsync(RefreshReason.Scheduled);

    internal async Task RefreshAsync(RefreshReason reason)
    {
        if (_disposed || IsRunning)
        {
            return;
        }

        _timer.Stop();
        IsRunning = true;
        RefreshCommand.NotifyCanExecuteChanged();
        bool success = false;

        try
        {
            if (reason != RefreshReason.Retry)
            {
                _sinceFullRefresh?.Restart();
            }

            success = await _refresh(reason);
        }
        finally
        {
            IsRunning = false;
            if (!_disposed)
            {
                var remaining = _interval - (_sinceFullRefresh?.Elapsed ?? TimeSpan.Zero);
                bool retry = !success && _retryInterval < remaining;
                _nextReason = retry ? RefreshReason.Retry : RefreshReason.Scheduled;
                var delay = retry ? _retryInterval : remaining;
                _timer.Interval = delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(1);
                _timer.Start();
                RefreshCommand.NotifyCanExecuteChanged();
            }
        }
    }

    internal static bool IsConnectionFailure(Exception error) => error.GetBaseException() is
        System.Net.Sockets.SocketException or TimeoutException or HttpIOException
        || error is HttpRequestException { StatusCode: null } or OperationCanceledException;

    public void Dispose()
    {
        _disposed = true;
        _network.NetworkRestored -= RequestRefresh;
        _timer.Stop();
        RefreshCommand.NotifyCanExecuteChanged();
    }
}
