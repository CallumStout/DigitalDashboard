using System.Collections.Generic;

namespace DigitalDashboard.Models;

public record SpotifyLibraryItem(string Name, string Subtitle, string Uri, bool IsPlaylist = false, string? ArtworkUrl = null);

public enum SpotifyCategory { LikedSongs, Playlists, Recent, TopTracks, Search }

public record SpotifyLibraryPage(IReadOnlyList<SpotifyLibraryItem> Items, int? NextOffset);
