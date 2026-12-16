using System.Collections.Generic;
using System.Threading.Tasks;
using DigitalDashboard.Models;
using SpotifyAPI.Web;

namespace DigitalDashboard.Services;

public interface ISpotifyService
{
    Task<CurrentlyPlayingContext?> GetCurrentlyPlayingAsync();
    Task<IReadOnlyList<Device>> GetDevicesAsync();
    Task TransferPlaybackAsync(string deviceId);
    Task SetVolumeAsync(int percent);

    Task<SpotifyLibraryPage> GetLibraryAsync(SpotifyCategory category, int offset, string query);
    Task PlayAsync(SpotifyLibraryItem item, IReadOnlyList<string>? trackUris = null);
    Task SetShuffleAsync(bool enabled);
    Task SetRepeatAsync(string mode);

    Task PauseAsync();

    Task ResumeAsync();

    Task NextTrackAsync();

    Task PreviousTrackAsync();
}
