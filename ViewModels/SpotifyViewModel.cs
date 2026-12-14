using System;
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
    private readonly SemaphoreSlim _requests = new(1, 1);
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
    [ObservableProperty] private string _deviceLabel = "Open Spotify on your listening device";
    [ObservableProperty] private string _playbackError = "";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _elapsed = "0:00";
    [ObservableProperty] private string _duration = "0:00";
    [ObservableProperty] private bool _shuffleEnabled;
    [ObservableProperty] private string _repeatMode = "off";

    [RelayCommand]
    private Task PlayItemAsync(SpotifyLibraryItem item)
    {
        if (item == null || _disposed || IsLoading)
        {
            return Task.CompletedTask;
        }

        return UpdateAsync(Library.PreparePlayback(item));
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
    private async Task UpdateAsync(Func<Task>? command = null)
    {
        if (_disposed || IsLoading || (command == null && _isRefreshing))
        {
            return;
        }

        // Poll quietly. A user command can wait for the current read without
        // being dropped, while only user actions change button appearance.
        if (command == null)
        {
            _isRefreshing = true;
        }
        else
        {
            IsLoading = true;
        }

        bool acquired = false;
        try
        {
            await _requests.WaitAsync(_token);
            acquired = true;
            if (command != null)
            {
                Status = "Updating…";
                PlaybackError = "";
                await command().WaitAsync(_token);
            }

            var playback = await _spotifyService.GetCurrentlyPlayingAsync().WaitAsync(_token);

            if (_disposed)
            {
                return;
            }

            var track = playback?.Item as FullTrack;

            TrackName = track?.Name ?? "Nothing playing";
            ArtistName = track == null ? "Open Spotify on a device" :
                string.Join(", ", track.Artists?.Select(artist => artist.Name) ?? Enumerable.Empty<string>());
            IsConnected = true;
            HasPlayback = playback?.Device != null && !playback.Device.IsRestricted;
            DeviceLabel = playback?.Device == null ? "Open Spotify on your listening device"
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
            Console.Error.WriteLine($"Spotify request failed: {ex}");

            if (_disposed)
            {
                return;
            }

            if (command != null)
            {
                PlaybackError = "Could not control Spotify. Start playback on your device and check Premium access.";
                return;
            }
            IsConnected = false;
            DeviceLabel = "Spotify unavailable · reconnecting";
            _progressClock.Reset();
            _progressAnchorMs = _durationMs = 0;
            ProgressPercent = 0;
            Elapsed = Duration = "0:00";
            HasPlayback = false;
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
            if (acquired)
            {
                _requests.Release();
            }

            if (command == null)
            {
                _isRefreshing = false;
            }
            else if (!_disposed)
            {
                IsLoading = false;
            }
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
    }
}
