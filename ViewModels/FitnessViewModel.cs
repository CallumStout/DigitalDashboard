using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DigitalDashboard.Models;
using DigitalDashboard.Services;
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DigitalDashboard.ViewModels;

public partial class FitnessViewModel : ViewModelBase, IDisposable
{
    private const string Missing = "—";
    private readonly CancellationTokenSource _cancellation = new();
    private readonly IGarminService _garminService;
    private readonly RefreshScheduler _refreshScheduler;
    private GarminFitness? _previous;
    private DateTime _readingDate;
    private bool _isDisposed;

    [ObservableProperty] private string _watchSync = "Watch sync unknown";
    [ObservableProperty] private bool _isStale;
    [ObservableProperty] private string _status = "Connecting to Garmin…";
    [ObservableProperty] private string _steps = Missing;
    [ObservableProperty] private string _goal = Missing;
    [ObservableProperty] private double _stepProgress;
    [ObservableProperty] private string _calories = Missing;
    [ObservableProperty] private string _restingHeartRate = Missing;
    [ObservableProperty] private string _bodyBattery = Missing;
    [ObservableProperty] private string _sleepScore = Missing;
    [ObservableProperty] private string _sleepDuration = Missing;
    [ObservableProperty] private string _runTitle = Missing;
    [ObservableProperty] private string _runDistance = Missing;
    [ObservableProperty] private string _runDuration = Missing;
    [ObservableProperty] private string _runPace = Missing;
    [ObservableProperty] private FitnessActivity[] _recentActivities = [];
    [ObservableProperty] private string _activityMessage = "Loading activities…";

    public IAsyncRelayCommand RefreshCommand => _refreshScheduler.RefreshCommand;

    public FitnessViewModel(IGarminService garminService)
    {
        _garminService = garminService;
        _refreshScheduler = new RefreshScheduler(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1), _ => RefreshAsync());
        _refreshScheduler.RequestRefresh();
    }

    public void OnNetworkRestored()
    {
        _refreshScheduler.RequestRefresh();
    }

    private async Task<bool> RefreshAsync()
    {
        GarminFitness data;
        try
        {
            data = await _garminService.GetFitnessAsync(_cancellation.Token);
        }
        catch (OperationCanceledException) when (_isDisposed)
        {
            return false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Garmin refresh failed: {ex.Message}");
            data = new GarminFitness(null, null, null, null, null);
        }

        if (_isDisposed)
        {
            return false;
        }

        var complete = data is (not null, not null, not null, not null, not null);
        ApplyResponse(data, !complete);
        return complete;
    }

    private void ApplyResponse(GarminFitness data, bool retry)
    {
        var now = DateTime.Now;
        // Only carry daily readings across failed requests within the same day.
        var previous = _readingDate == now.Date ? _previous : null;
        var readings = new GarminFitness(
            data.Summary ?? previous?.Summary,
            data.Sleep ?? previous?.Sleep,
            data.HeartRate ?? previous?.HeartRate,
            data.BodyBattery ?? previous?.BodyBattery,
            data.Activities ?? _previous?.Activities);

        UpdateFitness(readings);
        _readingDate = now.Date;
        _previous = readings;

        var sync = GetWatchSync(readings.Summary?.LastSyncTimestampGMT ?? default);
        var oldSync = sync.HasValue && now - sync.Value >= TimeSpan.FromMinutes(30);
        IsStale = retry || oldSync;
        WatchSync = sync.HasValue ? $"Watch synced {sync:d MMM HH:mm}" : "Watch sync unknown";
        if (oldSync)
        {
            WatchSync += " · Stale";
        }

        if (retry)
        {
            var unavailable = data is (null, null, null, null, null) ? "Garmin offline" : "Partial update";
            Status = $"{unavailable} · Retrying in 1 min";
            if (readings != data)
            {
                Status += " · Showing saved data";
            }
            return;
        }

        var waiting = Steps == Missing && Calories == Missing && RestingHeartRate == Missing
            && BodyBattery == Missing && SleepDuration == Missing && SleepScore == Missing;
        Status = waiting ? $"Checked {now:HH:mm} · Waiting for today’s readings" : $"Garmin checked {now:HH:mm}";
    }

    private static DateTime? GetWatchSync(JsonElement timestamp)
    {
        if (timestamp.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(timestamp.GetString(),
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var sync))
        {
            return sync.LocalDateTime;
        }

        if (timestamp.ValueKind == JsonValueKind.Number && timestamp.TryGetInt64(out var milliseconds)
            && milliseconds is > 0 and <= 253402300799999)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).LocalDateTime;
        }

        return null;
    }

    private void UpdateFitness(GarminFitness data)
    {
        var summary = data.Summary;
        Steps = summary?.TotalSteps?.ToString("N0") ?? Missing;
        Goal = summary?.DailyStepGoal?.ToString("N0") ?? Missing;
        StepProgress = summary?.DailyStepGoal is > 0 && summary.TotalSteps.HasValue
            ? Math.Clamp((double)summary.TotalSteps.Value / summary.DailyStepGoal.Value, 0, 1)
            : 0;
        Calories = summary?.TotalKilocalories?.ToString("N0") ?? Missing;
        RestingHeartRate = (data.HeartRate?.RestingHeartRate ?? summary?.RestingHeartRate)?.ToString() ?? Missing;

        var battery = data.BodyBattery?
            .SelectMany(day => day?.BodyBatteryValuesArray ?? [])
            .LastOrDefault(sample => sample is [_, >= 0 and <= 100, ..]);
        BodyBattery = (battery?[1] ?? summary?.BodyBatteryMostRecentValue)?.ToString() ?? Missing;

        var sleep = data.Sleep?.DailySleepDTO;
        SleepScore = sleep?.SleepScores?.Overall?.Value?.ToString() ?? Missing;
        SleepDuration = sleep?.SleepTimeSeconds is int seconds
            ? $"{seconds / 3600}h {seconds / 60 % 60:D2}m"
            : Missing;

        UpdateActivities(data.Activities);
    }

    private void UpdateActivities(GarminActivity[]? activities)
    {
        var recent = (activities ?? [])
            .OfType<GarminActivity>()
            .OrderByDescending(activity => activity.StartTimeLocal, StringComparer.Ordinal)
            .ToArray();

        RecentActivities = recent.Select(activity => new FitnessActivity(
            activity.ActivityName ?? "Activity", FormatDate(activity.StartTimeLocal),
            FormatDistance(activity.Distance), FormatDuration(activity.Duration))).ToArray();
        ActivityMessage = activities == null ? "Activities unavailable" : "No recent activities";

        var run = recent.FirstOrDefault(activity => activity.ActivityType?.TypeKey is string key
            && (key == "running" || key.EndsWith("_running", StringComparison.Ordinal)));

        RunTitle = run == null
            ? (activities == null ? "Run unavailable" : "No recent run")
            : $"{run.ActivityName ?? "Running"} · {FormatDate(run.StartTimeLocal)}";
        RunDistance = FormatDistance(run?.Distance);
        RunDuration = FormatDuration(run?.Duration);
        RunPace = run?.Distance is > 0 && run.Duration is > 0
            ? FormatDuration(run.Duration * 1000 / run.Distance)
            : Missing;
    }

    private static string FormatDate(string? value)
    {
        return DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date.ToString("d MMM") : Missing;
    }

    private static string FormatDistance(double? metres)
    {
        return metres is > 0 ? $"{metres / 1000:0.00} km" : Missing;
    }

    private static string FormatDuration(double? seconds)
    {
        if (seconds is not > 0 or > int.MaxValue)
        {
            return Missing;
        }

        var time = TimeSpan.FromSeconds(Math.Round(seconds.Value));
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}"
            : $"{time.Minutes}:{time.Seconds:D2}";
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _refreshScheduler.Dispose();
        _cancellation.Cancel();
        _cancellation.Dispose();
    }
}

public sealed record FitnessActivity(string Name, string Date, string Distance, string Duration);
