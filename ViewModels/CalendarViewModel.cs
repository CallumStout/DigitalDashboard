using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using DigitalDashboard.Models;
using DigitalDashboard.Services;

namespace DigitalDashboard.ViewModels;

public sealed partial class CalendarViewModel : ViewModelBase, IDisposable
{
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly RefreshScheduler _scheduler;
    private bool _isDisposed;
    private readonly ICalendarService _calendarService;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCalendarEvents))]
    private IReadOnlyList<CalendarEventModel> _calendarEvents = [];

    public bool HasNoCalendarEvents => CalendarEvents.Count == 0;

    public CalendarViewModel(ICalendarService calendarService, INetworkMonitor network)
    {
        _calendarService = calendarService;
        _scheduler = new RefreshScheduler(network, TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(30),
            RefreshAsync, preserveFullRefreshInterval: true);
        _scheduler.RequestRefresh();
    }

    private async Task<bool> RefreshAsync(RefreshReason reason)
    {
        try
        {
            var events = await _calendarService.GetUpcomingEventsAsync(_cancellationTokenSource.Token);
            if (!_isDisposed)
            {
                CalendarEvents = events;
            }

            return true;
        }
        catch (OperationCanceledException) when (_isDisposed)
        {
            return false;
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Unable to update calendar: {exception.Message}");
            return !RefreshScheduler.IsConnectionFailure(exception);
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
