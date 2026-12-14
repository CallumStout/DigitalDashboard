using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace DigitalDashboard.Services;

public sealed class SpotifyArtworkService(HttpClient client)
{
    private readonly SemaphoreSlim _covers = new(4, 4);

    public async Task<Bitmap?> LoadAsync(string? url, bool thumbnail, CancellationToken token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && (thumbnail || uri.Scheme != Uri.UriSchemeHttp)))
        {
            return null;
        }

        bool acquired = false;
        try
        {
            if (thumbnail)
            {
                await _covers.WaitAsync(token);
                acquired = true;
            }

            byte[] bytes = await client.GetByteArrayAsync(uri, token);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(bytes, writable: false);
            return thumbnail ? Bitmap.DecodeToWidth(stream, 160) : new Bitmap(stream);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Debug.WriteLine($"Spotify artwork failed: {ex.Message}"); }
        finally
        {
            if (acquired)
            {
                _covers.Release();
            }
        }
        return null;
    }

    public static Bitmap? CreateBackdrop(Bitmap? artwork)
    {
        try
        {
            return artwork?.CreateScaledBitmap(new(12, 12), BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Spotify artwork backdrop failed: {ex.Message}");
            return null;
        }
    }
}
