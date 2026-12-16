using DigitalDashboard.Models;
using DigitalDashboard.Services;
using SpotifyAPI.Web;

namespace DigitalDashboard.Tests;

internal sealed class TestNetwork : INetworkMonitor
{
    public event Action? NetworkRestored;
    public void Restore() => NetworkRestored?.Invoke();
}

internal sealed class TestClock : IClockService
{
    public DateTime Now { get; set; } = new(2026, 12, 14, 12, 34, 56);
    public DateTime GetCurrentTime() => Now;
}

internal sealed class TestDevices : ISmartDeviceService
{
    public SmartDeviceModel Device { get; } = new()
    {
        Id = "bulb",
        Name = "Lamp",
        Available = true,
        IsOn = false,
        Capabilities = new() { Brightness = true, ColourTemperature = true }
    };
    public int BrightnessWrites { get; private set; }
    public TaskCompletionSource<List<SmartDeviceModel>>? PendingList { get; set; }

    public Task<List<SmartDeviceModel>> GetDevicesAsync(CancellationToken token) =>
        PendingList?.Task ?? Task.FromResult<List<SmartDeviceModel>>([Device]);

    public Task<SmartDeviceModel> GetStateAsync(string id, CancellationToken token) => Task.FromResult(Device);

    public Task SetPowerAsync(string id, bool enabled, CancellationToken token)
    {
        Device.IsOn = enabled;
        return Task.CompletedTask;
    }

    public Task SetBrightnessAsync(string id, int value, CancellationToken token)
    {
        BrightnessWrites++;
        return Task.CompletedTask;
    }

    public Task SetPresetAsync(string id, string preset, CancellationToken token) => Task.CompletedTask;
}

internal sealed class TestData : IWeatherService, ICalendarService, IGarminService
{
    public List<string> Requests { get; } = [];
    public string? FailedLocation { get; set; }

    public Task<Weather> GetCurrentWeatherAsync(WeatherLocation location, CancellationToken token)
    {
        Requests.Add(location.Name);
        if (location.Name == FailedLocation)
        {
            throw new HttpRequestException();
        }

        return Task.FromResult(new Weather { Temperature = 10 });
    }

    public Task<IReadOnlyList<CalendarEventModel>> GetUpcomingEventsAsync(CancellationToken token) =>
        Task.FromResult<IReadOnlyList<CalendarEventModel>>([]);

    public Task<GarminFitness> GetFitnessAsync(CancellationToken token) =>
        Task.FromResult(new GarminFitness(null, null, null, null, null));
}

internal sealed class TestSpotify : ISpotifyService
{
    public List<Device> Devices { get; } = [];
    public CurrentlyPlayingContext? Playback { get; set; }
    public Task<CurrentlyPlayingContext?>? PendingPlayback { get; set; }
    public IReadOnlyList<string>? PlayedTracks { get; private set; }
    public SpotifyLibraryItem? PlayedItem { get; private set; }
    public SpotifyLibraryPage? FirstPage { get; set; }
    public int LibraryRequests { get; private set; }
    public Task<CurrentlyPlayingContext?> GetCurrentlyPlayingAsync() => PendingPlayback ?? Task.FromResult(Playback);
    public Task<IReadOnlyList<Device>> GetDevicesAsync() => Task.FromResult<IReadOnlyList<Device>>(Devices);

    public Task TransferPlaybackAsync(string deviceId)
    {
        Device target = Devices.SingleOrDefault(device => device.Id == deviceId)
            ?? throw new InvalidOperationException("The test device is no longer available.");

        foreach (Device device in Devices)
        {
            device.IsActive = device == target;
        }
        Playback!.Device = target;

        return Task.CompletedTask;
    }

    public Task SetVolumeAsync(int percent)
    {
        Playback!.Device.VolumePercent = percent;

        return Task.CompletedTask;
    }

    public Task<SpotifyLibraryPage> GetLibraryAsync(SpotifyCategory category, int offset, string query)
    {
        LibraryRequests++;

        if (offset == 0 && FirstPage != null)
        {
            return Task.FromResult(FirstPage);
        }

        string name = category == SpotifyCategory.Search ? query : "Track";

        return Task.FromResult(new SpotifyLibraryPage([new(name, "Artist", "spotify:track:1")], null));
    }

    public Task PlayAsync(SpotifyLibraryItem item, IReadOnlyList<string>? trackUris = null)
    {
        PlayedItem = item;
        PlayedTracks = trackUris;
        Playback = new CurrentlyPlayingContext
        {
            Device = Playback?.Device ?? new Device { IsActive = true },
            Item = new FullTrack { Name = item.Name, Uri = item.Uri },
            IsPlaying = true
        };

        return Task.CompletedTask;
    }

    public Task SetShuffleAsync(bool enabled) => Task.CompletedTask;
    public Task SetRepeatAsync(string mode) => Task.CompletedTask;
    public Task PauseAsync() => Task.CompletedTask;
    public Task ResumeAsync() => Task.CompletedTask;
    public Task NextTrackAsync() => Task.CompletedTask;
    public Task PreviousTrackAsync() => Task.CompletedTask;
}
