using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DigitalDashboard.Models;

namespace DigitalDashboard.Services;

internal static class SpotifyPlaybackQueue
{
    // Preserve the selection and full collection even if the user changes pages during playback setup.
    public static async Task<string[]> BuildAsync(SpotifyLibraryItem item, List<SpotifyLibraryItem> tracks,
        int? nextOffset, Func<int, Task<SpotifyLibraryPage>> fetch, CancellationToken token)
    {
        while (nextOffset is int offset)
        {
            token.ThrowIfCancellationRequested();
            var page = await fetch(offset).WaitAsync(token);
            tracks.AddRange(page.Items);
            nextOffset = page.NextOffset;
        }

        int selected = tracks.FindIndex(track => track.Uri == item.Uri);
        if (selected < 0)
        {
            return [item.Uri];
        }

        return tracks.Skip(selected)
            .Where(track => !track.IsPlaylist && track.Uri.StartsWith("spotify:track:", StringComparison.Ordinal))
            .Select(track => track.Uri).ToArray();
    }
}
