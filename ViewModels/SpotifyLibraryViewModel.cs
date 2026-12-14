using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DigitalDashboard.Models;
using DigitalDashboard.Services;

namespace DigitalDashboard.ViewModels;

public sealed partial class SpotifyLibraryViewModel : ViewModelBase, IDisposable
{
    private readonly ISpotifyService _spotifyService;
    private readonly SpotifyArtworkService _artwork;
    private readonly INetworkMonitor _network;
    private readonly DispatcherTimer _retryTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private CancellationTokenSource? _libraryArtworkLifetime;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationToken _token;
    private bool _disposed;

    public SpotifyLibraryViewModel(ISpotifyService spotifyService, SpotifyArtworkService artwork, INetworkMonitor network)
    {
        _spotifyService = spotifyService;
        _artwork = artwork;
        _token = _lifetime.Token;
        _network = network;
        _network.NetworkRestored += RetryFailedLibrary;
        _retryTimer.Tick += (_, _) => RetryFailedLibrary();
        _retryTimer.Start();
    }

    [ObservableProperty] private bool _isBrowsing;
    [ObservableProperty] private bool _isLibraryLoading;
    [ObservableProperty] private bool _hasMore;
    [ObservableProperty] private bool _libraryFailed;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CategoryDescription))]
    [NotifyPropertyChangedFor(nameof(CategoryTitle))]
    private SpotifyCategory _category = SpotifyCategory.LikedSongs;
    public string CategoryTitle => Category switch
    {
        SpotifyCategory.LikedSongs => "Liked Songs",
        SpotifyCategory.TopTracks => "Top Tracks",
        _ => Category.ToString()
    };
    [ObservableProperty] private string _libraryStatus = "";
    [ObservableProperty] private string _searchQuery = "";
    [ObservableProperty] private bool _isSearch;
    [ObservableProperty] private bool _isKeyboardOpen;
    private int? _libraryOffset;
    private string _submittedQuery = "";
    public ObservableCollection<SpotifyLibraryItemViewModel> LibraryItems { get; } = [];
    public string CategoryDescription => Category switch
    {
        SpotifyCategory.LikedSongs => "Your favourites, always within reach.",
        SpotifyCategory.Playlists => "Find the soundtrack for right now.",
        SpotifyCategory.Recent => "Pick up where you left off.",
        SpotifyCategory.TopTracks => "The songs you keep coming back to.",
        _ => "Find your next favourite."
    };

    private void ClearLibrary()
    {
        _libraryOffset = 0;
        HasMore = false;
        _libraryArtworkLifetime?.Cancel();
        _libraryArtworkLifetime?.Dispose();
        _libraryArtworkLifetime = CancellationTokenSource.CreateLinkedTokenSource(_token);
        foreach (var item in LibraryItems)
        {
            item.Dispose();
        }

        LibraryItems.Clear();
    }

    private async Task LoadLibraryArtworkAsync(SpotifyLibraryItemViewModel item, CancellationToken token)
    {
        var cover = await _artwork.LoadAsync(item.Item.ArtworkUrl, thumbnail: true, token);
        if (token.IsCancellationRequested || _disposed)
        {
            cover?.Dispose();
        }
        else
        {
            item.Artwork = cover;
        }
    }

    [RelayCommand]
    private async Task BrowseAsync(SpotifyCategory category)
    {
        if (_disposed || IsLibraryLoading)
        {
            return;
        }

        Category = category;
        IsSearch = category == SpotifyCategory.Search;
        _submittedQuery = "";
        IsBrowsing = true;
        IsKeyboardOpen = IsSearch;
        ClearLibrary();
        LibraryFailed = false;
        LibraryStatus = IsSearch ? "Enter a song or artist to search" : "";
        if (!IsSearch)
        {
            await LoadLibraryAsync();
        }
    }

    [RelayCommand]
    private void CloseLibrary()
    {
        IsKeyboardOpen = false;
        IsBrowsing = false;
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (_disposed || IsLibraryLoading || string.IsNullOrWhiteSpace(SearchQuery))
        {
            return;
        }

        IsKeyboardOpen = false;
        _submittedQuery = SearchQuery.Trim();
        ClearLibrary();
        await LoadLibraryAsync();
    }

    [RelayCommand]
    private async Task LoadLibraryAsync()
    {
        if (_disposed || IsLibraryLoading || !_libraryOffset.HasValue || (IsSearch && string.IsNullOrWhiteSpace(_submittedQuery)))
        {
            return;
        }

        IsLibraryLoading = true;
        LibraryFailed = false;
        LibraryStatus = "Loading…";
        try
        {
            var page = await _spotifyService.GetLibraryAsync(Category, _libraryOffset.Value, _submittedQuery).WaitAsync(_token);
            if (_disposed)
            {
                return;
            }

            _libraryArtworkLifetime ??= CancellationTokenSource.CreateLinkedTokenSource(_token);
            foreach (var item in page.Items)
            {
                var row = new SpotifyLibraryItemViewModel(item);
                LibraryItems.Add(row);
                _ = LoadLibraryArtworkAsync(row, _libraryArtworkLifetime.Token);
            }
            _libraryOffset = page.NextOffset;
            HasMore = _libraryOffset.HasValue;
            LibraryStatus = LibraryItems.Count == 0 ? "No music found" : $"{LibraryItems.Count} items";
        }
        catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (!_disposed)
            {
                LibraryFailed = true;
                LibraryStatus = "Unable to load music. Tap Retry.";
            }
        }
        finally
        {
            if (!_disposed)
            {
                IsLibraryLoading = false;
            }
        }
    }

    internal Func<Task> PreparePlayback(SpotifyLibraryItem item)
    {
        IsBrowsing = false;
        if (item.IsPlaylist)
        {
            return () => _spotifyService.PlayAsync(item);
        }

        var tracks = LibraryItems.Select(row => row.Item).ToList();
        var category = Category;
        string query = _submittedQuery;
        int? nextOffset = HasMore ? _libraryOffset : null;
        return async () =>
        {
            string[] sequence = await SpotifyPlaybackQueue.BuildAsync(item, tracks, nextOffset,
                offset => _spotifyService.GetLibraryAsync(category, offset, query), _token);
            _token.ThrowIfCancellationRequested();
            await _spotifyService.PlayAsync(item, sequence).WaitAsync(_token);
        };
    }

    private void RetryFailedLibrary()
    {
        if (IsBrowsing && LibraryFailed)
        {
            _ = LoadLibraryAsync();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _network.NetworkRestored -= RetryFailedLibrary;
        _retryTimer.Stop();
        _lifetime.Cancel();
        _libraryArtworkLifetime?.Dispose();
        foreach (var item in LibraryItems)
        {
            item.Dispose();
        }

        LibraryItems.Clear();
        _lifetime.Dispose();
    }
}
