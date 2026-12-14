using System;
using System.Globalization;

namespace DigitalDashboard.ViewModels;

internal static class FitnessFormatting
{
    internal const string Missing = "—";

    internal static string FormatDate(string? value)
    {
        return DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date.ToString("d MMM") : Missing;
    }

    internal static string FormatDistance(double? metres) => metres is > 0 ? $"{metres / 1000:0.00} km" : Missing;

    internal static string FormatDuration(double? seconds)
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
}
