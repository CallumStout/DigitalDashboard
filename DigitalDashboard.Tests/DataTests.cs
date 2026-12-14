using System.Text.Json;
using DigitalDashboard.Configuration;
using DigitalDashboard.Models;
using DigitalDashboard.Services;
using DigitalDashboard.ViewModels;
using Xunit;

namespace DigitalDashboard.Tests;

public class DataTests
{
    [Fact]
    public void ExistingSettingsKeepLocalBridges()
    {
        var settings = SettingsLoader.Parse("""{"WeatherLocations":[]}""");
        Assert.Equal("http://127.0.0.1:8765/", settings.TapoBaseAddress);
        Assert.Equal("http://127.0.0.1:8766/", settings.GarminBaseAddress);
    }

    [Fact]
    public void BridgeAddressesSupportCustomPathsAndRejectInvalidUrls()
    {
        var settings = SettingsLoader.Parse("""{"WeatherLocations":[],"TapoBaseAddress":"https://home.test/tapo/"}""");
        Assert.Equal("https://home.test/tapo/", settings.TapoBaseAddress);
        Assert.Throws<InvalidDataException>(() =>
            SettingsLoader.Parse("""{"WeatherLocations":[],"GarminBaseAddress":"invalid"}"""));
    }

    private static readonly GarminFitness _empty = new(null, null, null, null, null);

    [Fact]
    public void PartialUpdatesPreserveDailyReadingsOnlyUntilMidnight()
    {
        var clock = new TestClock();
        var processor = new FitnessDataProcessor(clock);
        var first = processor.Process(new(new(100, 500, 20, 60, 80), new(null), new(60), [], []));
        Assert.False(first.NeedsRetry);
        var partial = processor.Process(_empty with { HeartRate = new(65) });
        Assert.True(partial.NeedsRetry);
        Assert.Equal(100, partial.Data.Summary?.TotalSteps);
        Assert.Equal(65, partial.Data.HeartRate?.RestingHeartRate);
        clock.Now = clock.Now.Date.AddDays(1);
        var next = processor.Process(_empty);
        Assert.Null(next.Data.Summary);
        Assert.Null(next.Data.HeartRate);
        Assert.Same(first.Data.Activities, next.Data.Activities);
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public void WatchSyncHasThirtyMinuteThreshold(int minutes, bool stale)
    {
        var clock = new TestClock();
        var sync = new DateTimeOffset(clock.Now.AddMinutes(-minutes));
        var stamp = JsonSerializer.SerializeToElement(sync.ToUnixTimeMilliseconds());
        var processor = new FitnessDataProcessor(clock);
        Assert.Equal(stale, processor.Process(_empty with { Summary = new(null, null, null, null, null, stamp) }).OldSync);
    }

    [Fact]
    public void RunPaceUsesKilometresAndHandlesMissingDistance()
    {
        var run = new GarminActivity("Run", null, null, 5000, 1500);
        Assert.Equal("5:00", FitnessFormatting.FormatDuration(FitnessDataProcessor.PaceSecondsPerKm(run)));
        Assert.Null(FitnessDataProcessor.PaceSecondsPerKm(run with { Distance = 0 }));
    }

    [Fact]
    public async Task QueueStartsAtSelectionAndFollowsAllOffsets()
    {
        static SpotifyLibraryItem Track(int n) => new($"Track {n}", "", $"spotify:track:{n}");
        var offsets = new List<int>();
        string[] queue = await SpotifyPlaybackQueue.BuildAsync(Track(2), [Track(1), Track(2)], 10, offset =>
        {
            offsets.Add(offset);
            return Task.FromResult(offset == 10
                ? new SpotifyLibraryPage([Track(3)], 20)
                : new SpotifyLibraryPage([new("List", "", "spotify:playlist:1", true), Track(4)], null));
        }, default);
        Assert.Equal([10, 20], offsets);
        Assert.Equal([Track(2).Uri, Track(3).Uri, Track(4).Uri], queue);
    }
}
