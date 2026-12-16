using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DigitalDashboard.Models;
using SpotifyAPI.Web;

namespace DigitalDashboard.Services;

public class SpotifyService : ISpotifyService
{
    private readonly SpotifyAuthenticationService _authenticationService;
    private readonly SemaphoreSlim _initializationLock = new(1, 1);
    private SpotifyClient? _client;

    public SpotifyService(SpotifyAuthenticationService authenticationService)
    {
        _authenticationService = authenticationService;
    }

    private async Task<SpotifyClient> GetClientAsync()
    {
        if (_client != null)
        {
            return _client;
        }

        await _initializationLock.WaitAsync();

        try
        {
            _client ??= await _authenticationService.CreateClientAsync();

            return _client;
        }
        finally
        {
            _initializationLock.Release();
        }
    }

    public async Task<CurrentlyPlayingContext?> GetCurrentlyPlayingAsync()
    {
        var client = await GetClientAsync();

        return await client.Player.GetCurrentPlayback();
    }

    public async Task<IReadOnlyList<Device>> GetDevicesAsync()
    {
        SpotifyClient client = await GetClientAsync();
        DeviceResponse response = await client.Player.GetAvailableDevices();

        return response.Devices ?? [];
    }

    public async Task TransferPlaybackAsync(string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        SpotifyClient client = await GetClientAsync();

        if (!await client.Player.TransferPlayback(new PlayerTransferPlaybackRequest([deviceId])))
        {
            throw new InvalidOperationException("Spotify did not accept the device transfer.");
        }
    }

    public async Task SetVolumeAsync(int percent)
    {
        SpotifyClient client = await GetClientAsync();

        if (!await client.Player.SetVolume(new PlayerVolumeRequest(Math.Clamp(percent, 0, 100))))
        {
            throw new InvalidOperationException("Spotify did not accept the volume change.");
        }
    }

    public async Task<SpotifyLibraryPage> GetLibraryAsync(SpotifyCategory category, int offset, string query)
    {
        var client = await GetClientAsync();
        int limit = category == SpotifyCategory.Search ? 10 : 50;
        int? Next(string? next) => next == null ? null : offset + limit;

        static SpotifyLibraryItem Map(FullTrack track) => new(
            track.Name, string.Join(", ", track.Artists.Select(artist => artist.Name)), track.Uri,
            ArtworkUrl: track.Album?.Images?.OrderBy(image => Math.Abs(image.Width - 160)).FirstOrDefault()?.Url);

        switch (category)
        {
            case SpotifyCategory.LikedSongs:
                var liked = await client.Library.GetTracks(new LibraryTracksRequest { Limit = limit, Offset = offset });
                return new(liked.Items?.Where(t => t.Track != null).Select(t => Map(t.Track)).ToArray() ?? [], Next(liked.Next));
            case SpotifyCategory.Playlists:
                var playlists = await client.Playlists.CurrentUsers(new PlaylistCurrentUsersRequest { Limit = limit, Offset = offset });
                var items = playlists.Items?.Where(p => p != null && !string.IsNullOrWhiteSpace(p.Uri))
                    .Select(p => new SpotifyLibraryItem(
                        p.Name ?? "Untitled playlist", p.Owner?.DisplayName ?? "Playlist", p.Uri!, true,
                        p.Images?.OrderBy(image => Math.Abs(image.Width - 160)).FirstOrDefault()?.Url))
                    .ToArray();
                return new(items ?? [], Next(playlists.Next));
            case SpotifyCategory.Recent:
                var recent = await client.Player.GetRecentlyPlayed(new PlayerRecentlyPlayedRequest { Limit = limit });
                return new(recent.Items?.Where(p => p.Track != null).Select(p => Map(p.Track)).DistinctBy(t => t.Uri).ToArray() ?? [], null);
            case SpotifyCategory.TopTracks:
                var top = await client.Personalization.GetTopTracks(new PersonalizationTopRequest { Limit = limit, Offset = offset });
                return new(top.Items?.Select(Map).ToArray() ?? [], Next(top.Next));
            case SpotifyCategory.Search:
                var search = await client.Search.Item(new SearchRequest(SearchRequest.Types.Track, query) { Limit = limit, Offset = offset });
                return new(search.Tracks?.Items?.Select(Map).ToArray() ?? [], Next(search.Tracks?.Next));
            default:
                throw new ArgumentException("Unknown Spotify category.", nameof(category));
        }
    }

    public async Task PlayAsync(SpotifyLibraryItem item, IReadOnlyList<string>? trackUris = null)
    {
        ArgumentNullException.ThrowIfNull(item);

        var client = await GetClientAsync();
        await client.Player.ResumePlayback(item.IsPlaylist
            ? new PlayerResumePlaybackRequest { ContextUri = item.Uri }
            : new PlayerResumePlaybackRequest { Uris = trackUris?.ToList() ?? [item.Uri] });
    }

    public async Task SetShuffleAsync(bool enabled)
    {
        var client = await GetClientAsync();
        await client.Player.SetShuffle(new PlayerShuffleRequest(enabled));
    }

    public async Task SetRepeatAsync(string mode)
    {
        var client = await GetClientAsync();
        var state = mode == "track" ? PlayerSetRepeatRequest.State.Track
            : mode == "context" ? PlayerSetRepeatRequest.State.Context : PlayerSetRepeatRequest.State.Off;
        await client.Player.SetRepeat(new PlayerSetRepeatRequest(state));
    }

    public async Task PauseAsync()
    {
        var client = await GetClientAsync();

        await client.Player.PausePlayback();
    }

    public async Task ResumeAsync()
    {
        var client = await GetClientAsync();

        await client.Player.ResumePlayback();
    }

    public async Task NextTrackAsync()
    {
        var client = await GetClientAsync();

        await client.Player.SkipNext();
    }

    public async Task PreviousTrackAsync()
    {
        var client = await GetClientAsync();

        await client.Player.SkipPrevious();
    }
}
