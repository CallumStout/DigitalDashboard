using System.Text.Json;
using DigitalDashboard.Configuration;
using DigitalDashboard.Models;
using DigitalDashboard.Services;
using DigitalDashboard.ViewModels;
using NUnit.Framework;

namespace DigitalDashboard.Tests;

[TestFixture]
public class DataTests
{
    private static readonly GarminFitness _empty = new(null, null, null, null, null);

    [Test]
    public void ExistingSettingsKeepLocalBridges()
    {
        // Arrange
        const string Json = """{"WeatherLocations":[]}""";

        // Act
        var settings = SettingsLoader.Parse(Json);

        // Assert
        Assert.That(settings.TapoBaseAddress, Is.EqualTo("http://127.0.0.1:8765/"));
        Assert.That(settings.GarminBaseAddress, Is.EqualTo("http://127.0.0.1:8766/"));
    }

    [TestCase("http://home.test:8765/", "https://home.test/garmin/")]
    [TestCase("https://home.test/tapo/", "http://home.test:8766/")]
    public void BridgeAddressesSupportCustomPaths(string tapo, string garmin)
    {
        // Arrange
        string json = JsonSerializer.Serialize(new
        {
            WeatherLocations = Array.Empty<object>(),
            TapoBaseAddress = tapo,
            GarminBaseAddress = garmin
        });

        // Act
        var settings = SettingsLoader.Parse(json);

        // Assert
        Assert.That(settings.TapoBaseAddress, Is.EqualTo(tapo));
        Assert.That(settings.GarminBaseAddress, Is.EqualTo(garmin));
    }

    [TestCase("GarminBaseAddress", "invalid")]
    [TestCase("TapoBaseAddress", "ftp://home.test/")]
    [TestCase("GarminBaseAddress", "https://home.test/path")]
    public void InvalidBridgeAddressesAreRejected(string key, string address)
    {
        // Arrange
        string json = $$"""{"WeatherLocations":[],"{{key}}":"{{address}}"}""";

        // Act
        Action parse = () => SettingsLoader.Parse(json);

        // Assert
        Assert.That(parse, Throws.TypeOf<InvalidDataException>().With.Message.Contains(key));
    }

    [Test]
    public void PartialUpdateCombinesSavedStepsWithNewHeartRate()
    {
        // Arrange
        var processor = new FitnessDataProcessor(new TestClock());
        var first = processor.Process(new(new(100, 500, 20, 60, 80), new(null), new(60), [], []));

        // Act
        var result = processor.Process(_empty with { HeartRate = new(65) });

        // Assert
        Assert.That(first.NeedsRetry, Is.False);
        Assert.That(result.NeedsRetry, Is.True);
        Assert.That(result.Data.Summary?.TotalSteps, Is.EqualTo(100));
        Assert.That(result.Data.HeartRate?.RestingHeartRate, Is.EqualTo(65));
    }

    [Test]
    public void MidnightClearsDailyReadingsButPreservesActivities()
    {
        // Arrange
        var clock = new TestClock();
        var processor = new FitnessDataProcessor(clock);
        var first = processor.Process(new(new(100, 500, 20, 60, 80), new(null), new(60), [], []));
        clock.Now = clock.Now.Date.AddDays(1);

        // Act
        var result = processor.Process(_empty);

        // Assert
        Assert.That(result.Data.Summary, Is.Null);
        Assert.That(result.Data.HeartRate, Is.Null);
        Assert.That(result.Data.Activities, Is.SameAs(first.Data.Activities));
    }

    [TestCase(29, false)]
    [TestCase(30, true)]
    [TestCase(31, true)]
    public void WatchSyncHasThirtyMinuteThreshold(int minutes, bool stale)
    {
        // Arrange
        var clock = new TestClock();
        var sync = new DateTimeOffset(clock.Now.AddMinutes(-minutes));
        var stamp = JsonSerializer.SerializeToElement(sync.ToUnixTimeMilliseconds());
        var processor = new FitnessDataProcessor(clock);
        var data = _empty with { Summary = new(null, null, null, null, null, stamp) };

        // Act
        var reading = processor.Process(data);

        // Assert
        Assert.That(reading.OldSync, Is.EqualTo(stale));
    }

    [TestCase(5000d, 1500d, "5:00")]
    [TestCase(2000d, 550d, "4:35")]
    public void RunPaceUsesKilometres(double metres, double seconds, string expected)
    {
        // Arrange
        var run = new GarminActivity("Run", null, null, metres, seconds);

        // Act
        string pace = FitnessFormatting.FormatDuration(FitnessDataProcessor.PaceSecondsPerKm(run));

        // Assert
        Assert.That(pace, Is.EqualTo(expected));
    }

    [TestCase(0d, 1500d)]
    [TestCase(null, 1500d)]
    [TestCase(5000d, 0d)]
    [TestCase(5000d, null)]
    public void RunPaceRequiresPositiveDistanceAndDuration(double? metres, double? seconds)
    {
        // Arrange
        var run = new GarminActivity("Run", null, null, metres, seconds);

        // Act
        double? pace = FitnessDataProcessor.PaceSecondsPerKm(run);

        // Assert
        Assert.That(pace, Is.Null);
    }

    [Test]
    public async Task QueueStartsAtSelectionAndFollowsAllOffsets()
    {
        // Arrange
        static SpotifyLibraryItem Track(int n) => new($"Track {n}", "", $"spotify:track:{n}");
        var offsets = new List<int>();
        Task<SpotifyLibraryPage> Fetch(int offset)
        {
            offsets.Add(offset);
            return Task.FromResult(offset == 10
                ? new SpotifyLibraryPage([Track(3)], 20)
                : new SpotifyLibraryPage([new("List", "", "spotify:playlist:1", true), Track(4)], null));
        }

        // Act
        string[] queue = await SpotifyPlaybackQueue.BuildAsync(Track(2), [Track(1), Track(2)], 10, Fetch, default);

        // Assert
        Assert.That(offsets, Is.EqualTo(new[] { 10, 20 }));
        Assert.That(queue, Is.EqualTo(new[] { Track(2).Uri, Track(3).Uri, Track(4).Uri }));
    }
}
