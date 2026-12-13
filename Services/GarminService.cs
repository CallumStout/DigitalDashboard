using DigitalDashboard.Models;
using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DigitalDashboard.Services;

public sealed class GarminService : IGarminService
{
    private readonly HttpClient _httpClient;

    public GarminService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<GarminFitness> GetFitnessAsync(CancellationToken cancellationToken = default)
    {
        var summary = GetAsync<GarminSummary>("api/summary", cancellationToken);
        var sleep = GetAsync<GarminSleep>("api/sleep", cancellationToken);
        var heartRate = GetAsync<GarminHeartRate>("api/heartrate", cancellationToken);
        var battery = GetAsync<GarminBodyBattery[]>("api/bodybattery", cancellationToken);
        var activities = GetAsync<GarminActivity[]>("api/activities", cancellationToken);

        return new GarminFitness(await summary, await sleep, await heartRate, await battery, await activities);
    }

    private async Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken) where T : class
    {
        try
        {
            return await _httpClient.GetFromJsonAsync<T>(path, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or System.IO.IOException)
        {
            // A failed endpoint should not hide readings from the others.
            return null;
        }
    }
}
