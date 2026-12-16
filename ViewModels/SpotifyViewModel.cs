using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DigitalDashboard.Models;
using DigitalDashboard.Services;
using Material.Icons;
using SpotifyAPI.Web;

namespace DigitalDashboard.ViewModels;

public partial class SpotifyViewModel : ViewModelBase, IDisposable
{
    private readonly ISpotifyService _spotifyService;
    private readonly SpotifyArtworkService _artwork;
    private readonly INetworkMonitor _network;
    public SpotifyLibraryViewModel Library { get; }
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _progressTimer;
    private readonly Stopwatch _progressClock = new();
    private int _progressAnchorMs;
    private int _durationMs;
    private readonly CancellationTokenSource _lifetime = new();
    private int _playbackVersion;
    private bool _isRefreshing;
    private readonly CancellationToken _token;
    private string? _artworkUrl;
    private Bitmap? _albumBackdrop;
    private DateTime _artworkRetryAfter;
    private int _artworkVersion;
    private bool _disposed;

    [ObservableProperty] private string _trackName = "Connecting…";
    [ObservableProperty] private string _artistName = "Spotify";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArtwork))]
    private Bitmap? _albumArtwork;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaybackIcon))]
    [NotifyPropertyChangedFor(nameof(PlaybackLabel))]
    private bool _isPlaying;
    [ObservableProperty]
    private bool _isLoading;
    [ObservableProperty]
    private bool _hasPlayback;
    [ObservableProperty] private string _status = "Connecting";

    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private string _deviceLabel = "Choose a device";
    [ObservableProperty] private bool _isDevicePickerOpen;
    [ObservableProperty] private IReadOnlyList<SpotifyDeviceViewModel> _devices = [];
    [ObservableProperty] private string _deviceStatus = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeLabel))]
    [NotifyCanExecuteChangedFor(nameof(VolumeDownCommand), nameof(VolumeUpCommand))]
    private int? _volume;
    [ObservableProperty] private string _playbackError = "";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _elapsed = "0:00";
    [ObservableProperty] private string _duration = "0:00";
    [ObservableProperty] private bool _shuffleEnabled;
    [ObservableProperty] private string _repeatMode = "off";

    public string VolumeLabel => Volume.HasValue ? $"{Volume}%" : "—";

    private bool CanLowerVolume() => CanControl() && Volume > 0;
    private bool CanRaiseVolume() => CanControl() && Volume < 100;

    [RelayCommand(CanExecute = nameof(CanLowerVolume))]
    private Task VolumeDownAsync() => ChangeVolumeAsync(-5);

    [RelayCommand(CanExecute = nameof(CanRaiseVolume))]
    private Task VolumeUpAsync() => ChangeVolumeAsync(5);

    private Task ChangeVolumeAsync(int change)
    {
        return UpdateAsync(() => Volume is int current
            ? _spotifyService.SetVolumeAsync(Math.Clamp(current + change, 0, 100))
            : Task.CompletedTask);
    }

    [RelayCommand]
    private async Task OpenDevicePickerAsync()
    {
        IsDevicePickerOpen = true;
        await RefreshDevicesCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void CloseDevicePicker() => IsDevicePickerOpen = false;

    [RelayCommand]
    private async Task RefreshDevicesAsync()
    {
        Devices = [];
        DeviceStatus = "Looking for devices…";
        try
        {
            IReadOnlyList<Device> devices = await _spotifyService.GetDevicesAsync().WaitAsync(_token);
            Devices = devices.OrderByDescending(device => device.IsActive)
                .Select(device => new SpotifyDeviceViewModel(device)).ToArray();
            DeviceStatus = Devices.Count == 0 ? "No devices found. Wake your device and refresh." : "";
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Spotify device discovery failed: {ex}");
            DeviceStatus = "Could not load devices. Tap refresh to retry.";
        }
    }

    [RelayCommand]
    private Task SelectDeviceAsync(SpotifyDeviceViewModel? device)
    {
        if (device == null || !device.CanSelect || !Devices.Contains(device))
        {
            return Task.CompletedTask;
        }

        DeviceStatus = "Switching devices…";
        return UpdateAsync(() => _spotifyService.TransferPlaybackAsync(device.Id!), device.Id);
    }

    [RelayCommand]
    private Task PlayItemAsync(SpotifyLibraryItem item)
    {
        if (item == null || _disposed || IsLoading)
        {
            return Task.CompletedTask;
        }

        return UpdateAsync(() => Library.PlayAsync(item), selectedItem: item);
    }

    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task ToggleShuffleAsync() => UpdateAsync(() => _spotifyService.SetShuffleAsync(!ShuffleEnabled));

    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task CycleRepeatAsync() => UpdateAsync(() => _spotifyService.SetRepeatAsync(
        RepeatMode == "off" ? "context" : RepeatMode == "context" ? "track" : "off"));

    private static string FormatTime(int milliseconds) =>
        TimeSpan.FromMilliseconds(Math.Max(0, milliseconds)).ToString(@"m\:ss");

    public bool HasArtwork => AlbumArtwork != null;
    public Bitmap? AlbumBackdrop
    {
        get => _albumBackdrop;
        private set => SetProperty(ref _albumBackdrop, value);
    }
    public MaterialIconKind PlaybackIcon => IsPlaying ? MaterialIconKind.Pause : MaterialIconKind.Play;
    public string PlaybackLabel => IsPlaying ? "Pause Spotify" : "Play Spotify";

    public SpotifyViewModel(ISpotifyService spotifyService, SpotifyArtworkService artwork,
        SpotifyLibraryViewModel library, INetworkMonitor network)
    {
        _spotifyService = spotifyService;
        _artwork = artwork;
        Library = library;
        _network = network;
        _network.NetworkRestored += OnNetworkRestored;
        _token = _lifetime.Token;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _progressTimer.Tick += (_, _) => UpdateProgress();
        _progressTimer.Start();

        // Start after the window/view has been constructed, on Avalonia's UI thread.
        Dispatcher.UIThread.Post(async () => await RefreshAsync());
    }

    private void UpdateProgress()
    {
        double position = Math.Clamp(_progressAnchorMs + (IsPlaying ? _progressClock.Elapsed.TotalMilliseconds : 0), 0, _durationMs);
        ProgressPercent = _durationMs > 0 ? 100.0 * position / _durationMs : 0;
        Elapsed = FormatTime((int)position);
    }

    private bool CanControl() => !_disposed && !IsLoading && HasPlayback;

    [RelayCommand]
    private Task RefreshAsync() => UpdateAsync();

    private void OnNetworkRestored() => _ = RefreshAsync();

    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task TogglePlaybackAsync() => CanControl()
        ? UpdateAsync(IsPlaying ? _spotifyService.PauseAsync : _spotifyService.ResumeAsync)
        : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task NextTrackAsync() => CanControl() ? UpdateAsync(_spotifyService.NextTrackAsync) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanControl))]
    private Task PreviousTrackAsync() => CanControl() ? UpdateAsync(_spotifyService.PreviousTrackAsync) : Task.CompletedTask;

    // Timer ticks and bound commands run on the UI thread. Await preserves that
    // context, so there is no worker loop or per-property dispatcher queue.
    private async Task UpdateAsync(Func<Task>? command = null, string? transferDeviceId = null,
        SpotifyLibraryItem? selectedItem = null)
    {
        if (_disposed || IsLoading || (command == null && _isRefreshing))
        {
            return;
        }

        // Start commands immediately and ignore any older poll still in flight.
        int version = ++_playbackVersion;
        _isRefreshing = command == null;

        if (command != null)
        {
            IsLoading = true;
        }

        bool commandCompleted = false;
        try
        {
            if (command != null)
            {
                Status = "Updating…";
                PlaybackError = "";
                await command().WaitAsync(_token);
                commandCompleted = true;
            }

            var playback = await _spotifyService.GetCurrentlyPlayingAsync().WaitAsync(_token);

            if (selectedItem != null)
            {
                string? uri = selectedItem.IsPlaylist ? playback?.Context?.Uri : (playback?.Item as FullTrack)?.Uri;

                if (uri != selectedItem.Uri || playback?.IsPlaying != true)
                {
                    _ = RefreshAfterSelectionAsync(version);
                }
            }

            if (transferDeviceId != null)
            {
                if (playback?.Device?.Id != transferDeviceId)
                {
                    await Task.Delay(500, _token);
                    playback = await _spotifyService.GetCurrentlyPlayingAsync().WaitAsync(_token);
                }

                CloseDevicePicker();
            }

            if (_disposed || version != _playbackVersion)
            {
                return;
            }

            var track = playback?.Item as FullTrack;

            PlaybackError = "";
            TrackName = track?.Name ?? "Nothing playing";
            ArtistName = track == null ? "Spotify" :
                string.Join(", ", track.Artists?.Select(artist => artist.Name) ?? Enumerable.Empty<string>());
            IsConnected = true;
            HasPlayback = playback?.Device is { IsActive: true, IsRestricted: false };
            Volume = HasPlayback && playback!.Device.SupportsVolume ? playback.Device.VolumePercent : null;
            DeviceLabel = playback?.Device?.IsActive != true ? "Choose a device"
                : $"{(playback.IsPlaying ? "Playing" : "Connected")} on {playback.Device.Name}";
            _progressAnchorMs = playback?.ProgressMs ?? 0;
            _durationMs = track?.DurationMs ?? 0;
            _progressClock.Restart();
            Duration = FormatTime(track?.DurationMs ?? 0);

            ShuffleEnabled = playback?.ShuffleState ?? false;
            RepeatMode = playback?.RepeatState ?? "off";
            IsPlaying = track != null && playback!.IsPlaying;
            UpdateProgress();
            Status = track == null ? "Idle" : IsPlaying ? "Playing" : "Paused";

            var images = track?.Album?.Images;
            string? url = images?.OrderByDescending(image => image.Width).FirstOrDefault()?.Url
                ?? images?.FirstOrDefault()?.Url;

            // Cover downloads must not keep the transport buttons disabled.
            _ = UpdateArtworkAsync(url);
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }

        catch (Exception ex)
        {
            if (_disposed || version != _playbackVersion)
            {
                return;
            }

            Console.Error.WriteLine($"Spotify request failed: {ex}");

            if (command != null)
            {
                if (transferDeviceId != null && !commandCompleted)
                {
                    Devices = [];
                    DeviceStatus = "Could not switch devices. Refresh and try again.";
                }
                else if (commandCompleted)
                {
                    CloseDevicePicker();
                    PlaybackError = "Could not refresh playback. Retrying automatically.";
                }
                else
                {
                    PlaybackError = "Could not control Spotify. Check your device and Premium access.";
                }
                return;
            }
            IsConnected = false;
            DeviceLabel = "Spotify unavailable · reconnecting";
            _progressClock.Reset();
            _progressAnchorMs = _durationMs = 0;
            ProgressPercent = 0;
            Elapsed = Duration = "0:00";
            HasPlayback = false;
            Volume = null;
            IsPlaying = false;
            TrackName = "Spotify unavailable";
            ArtistName = "Retrying automatically";
            Status = "Offline";
            ReplaceArtwork(null);
            _artworkUrl = null;
            _artworkVersion++;
        }
        finally
        {
            if (version == _playbackVersion && !_disposed)
            {
                _isRefreshing = false;
                IsLoading = false;
            }
        }
    }

    private async Task RefreshAfterSelectionAsync(int version)
    {
        // Spotify can still report the previous song just after accepting Play.
        try
        {
            await Task.Delay(350, _token);

            if (version == _playbackVersion)
            {
                await RefreshAsync();
            }
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested)
        {
        }
    }

    private async Task UpdateArtworkAsync(string? url)
    {
        if (url == _artworkUrl && (HasArtwork || DateTime.UtcNow < _artworkRetryAfter))
        {
            return;
        }

        _artworkUrl = url;

        int version = ++_artworkVersion;

        _artworkRetryAfter = DateTime.UtcNow.AddMinutes(1);

        ReplaceArtwork(null);

        var cover = await _artwork.LoadAsync(url, thumbnail: false, _token);
        if (_disposed || version != _artworkVersion)
        {
            cover?.Dispose();
        }
        else
        {
            ReplaceArtwork(cover);
        }
    }

    partial void OnAlbumArtworkChanged(Bitmap? value)
    {
        var previous = AlbumBackdrop;
        AlbumBackdrop = SpotifyArtworkService.CreateBackdrop(value);
        previous?.Dispose();
    }

    private void ReplaceArtwork(Bitmap? bitmap)
    {
        var previous = AlbumArtwork;
        AlbumArtwork = bitmap;
        previous?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _progressTimer.Stop();
        _progressClock.Stop();
        _network.NetworkRestored -= OnNetworkRestored;
        _lifetime.Cancel();
        _lifetime.Dispose();
        ReplaceArtwork(null);
        NotifyPlaybackCommands();
    }

    partial void OnIsLoadingChanged(bool value) => NotifyPlaybackCommands();
    partial void OnHasPlaybackChanged(bool value) => NotifyPlaybackCommands();

    private void NotifyPlaybackCommands()
    {
        TogglePlaybackCommand.NotifyCanExecuteChanged();
        NextTrackCommand.NotifyCanExecuteChanged();
        PreviousTrackCommand.NotifyCanExecuteChanged();
        ToggleShuffleCommand.NotifyCanExecuteChanged();
        CycleRepeatCommand.NotifyCanExecuteChanged();
        VolumeDownCommand.NotifyCanExecuteChanged();
        VolumeUpCommand.NotifyCanExecuteChanged();
    }
}
