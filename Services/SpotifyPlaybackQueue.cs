using System;
using System.Collections.Generic;
using System.Linq;
using DigitalDashboard.Models;

namespace DigitalDashboard.Services;

internal static class SpotifyPlaybackQueue
{
    public static string[] Build(SpotifyLibraryItem item, IEnumerable<SpotifyLibraryItem> tracks)
    {
        return tracks.SkipWhile(track => track.Uri != item.Uri)
            .Where(track => !track.IsPlaylist && track.Uri.StartsWith("spotify:track:", StringComparison.Ordinal))
            .Select(track => track.Uri)
            .DefaultIfEmpty(item.Uri)
            .ToArray();
    }
}
