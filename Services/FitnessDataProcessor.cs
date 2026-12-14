using System;
using System.Globalization;
using System.Text.Json;
using DigitalDashboard.Models;

namespace DigitalDashboard.Services;

internal sealed record FitnessReading(GarminFitness Data, DateTime Now, DateTime? Sync, bool OldSync, bool NeedsRetry);

internal sealed class FitnessDataProcessor(IClockService clock)
{
    private GarminFitness? _previous;
    private DateTime _readingDate;

    public FitnessReading Process(GarminFitness data)
    {
        var now = clock.GetCurrentTime();
        var previous = _readingDate == now.Date ? _previous : null;
        var readings = new GarminFitness(
            data.Summary ?? previous?.Summary,
            data.Sleep ?? previous?.Sleep,
            data.HeartRate ?? previous?.HeartRate,
            data.BodyBattery ?? previous?.BodyBattery,
            data.Activities ?? _previous?.Activities);

        _readingDate = now.Date;
        _previous = readings;

        var sync = GetWatchSync(readings.Summary?.LastSyncTimestampGMT ?? default);
        bool oldSync = sync.HasValue && now - sync.Value >= TimeSpan.FromMinutes(30);

        bool complete = data is (not null, not null, not null, not null, not null);
        return new FitnessReading(readings, now, sync, oldSync, !complete);
    }

    private static DateTime? GetWatchSync(JsonElement timestamp)
    {
        if (timestamp.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(timestamp.GetString(),
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var sync))
        {
            return sync.LocalDateTime;
        }

        if (timestamp.ValueKind == JsonValueKind.Number && timestamp.TryGetInt64(out long milliseconds)
            && milliseconds is > 0 and <= 253402300799999)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).LocalDateTime;
        }

        return null;
    }

    public static double? PaceSecondsPerKm(GarminActivity? run) =>
        run?.Distance is > 0 && run.Duration is > 0 ? run.Duration * 1000 / run.Distance : null;
}
