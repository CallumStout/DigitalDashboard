using System;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DigitalDashboard.Services;

namespace DigitalDashboard.ViewModels;

public sealed partial class ClockViewModel : ViewModelBase, IDisposable
{
    private readonly IClockService _clockService;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool _isNightMode;

    public bool IsNightMode => _isNightMode;

    [ObservableProperty]
    private string _time = string.Empty;

    [ObservableProperty]
    private string _seconds = string.Empty;

    [ObservableProperty]
    private string _date = string.Empty;

    public ClockViewModel(IClockService clockService)
    {
        _clockService = clockService;
        _timer.Tick += (_, _) => UpdateClock();
        UpdateClock();
        _timer.Start();
    }

    internal void UpdateClock()
    {
        var now = _clockService.GetCurrentTime();

        SetProperty(ref _isNightMode, now.Hour is >= 23 or < 7, nameof(IsNightMode));
        Time = now.ToString("HH:mm");
        Seconds = now.ToString("ss");
        Date = now.ToString("dddd, dd MMMM");
    }

    public void Dispose() => _timer.Stop();
}
