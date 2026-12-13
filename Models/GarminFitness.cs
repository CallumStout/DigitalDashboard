using System.Text.Json;

namespace DigitalDashboard.Models;

public sealed record GarminFitness(
    GarminSummary? Summary,
    GarminSleep? Sleep,
    GarminHeartRate? HeartRate,
    GarminBodyBattery[]? BodyBattery,
    GarminActivity[]? Activities);

public sealed record GarminSummary(
    int? TotalSteps,
    int? DailyStepGoal,
    double? TotalKilocalories,
    int? RestingHeartRate,
    int? BodyBatteryMostRecentValue,
    JsonElement LastSyncTimestampGMT = default);

public sealed record GarminSleep(GarminDailySleep? DailySleepDTO);

public sealed record GarminDailySleep(int? SleepTimeSeconds, GarminSleepScores? SleepScores);

public sealed record GarminSleepScores(GarminScore? Overall);

public sealed record GarminScore(int? Value);

public sealed record GarminHeartRate(int? RestingHeartRate);

public sealed record GarminBodyBattery(long?[][]? BodyBatteryValuesArray);

public sealed record GarminActivity(
    string? ActivityName,
    string? StartTimeLocal,
    GarminActivityType? ActivityType,
    double? Distance,
    double? Duration);

public sealed record GarminActivityType(string? TypeKey);
