using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Threading.Tasks;

namespace DigitalDashboard.Services;

// One schedule per data source. All refresh requests run on the UI dispatcher.
internal sealed class RefreshScheduler : IDisposable
{
    private readonly DispatcherTimer _timer = new();
    private readonly TimeSpan _interval;
    private readonly TimeSpan _retryInterval;
    private readonly Func<bool, Task<bool>> _refresh;
    private bool _disposed;

    public IAsyncRelayCommand RefreshCommand { get; }
    public bool IsRunning { get; private set; }

    public RefreshScheduler(TimeSpan interval, TimeSpan retryInterval, Func<bool, Task<bool>> refresh)
    {
        _interval = interval;
        _retryInterval = retryInterval;
        _refresh = refresh;
        RefreshCommand = new AsyncRelayCommand(() => RefreshAsync(manual: true), () => !_disposed && !IsRunning);
        _timer.Tick += (_, _) => RequestRefresh();
    }

    public void RequestRefresh()
    {
        _ = RefreshAsync(manual: false);
    }

    private async Task RefreshAsync(bool manual)
    {
        if (_disposed || IsRunning)
        {
            return;
        }

        _timer.Stop();
        IsRunning = true;
        RefreshCommand.NotifyCanExecuteChanged();
        var success = false;

        try
        {
            success = await _refresh(manual);
        }
        finally
        {
            IsRunning = false;
            if (!_disposed)
            {
                _timer.Interval = success ? _interval : _retryInterval;
                _timer.Start();
                RefreshCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        RefreshCommand.NotifyCanExecuteChanged();
    }
}
