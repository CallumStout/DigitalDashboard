using System.Threading;
using System.Threading.Tasks;
using DigitalDashboard.Models;

namespace DigitalDashboard.Services;

public interface IWeatherService
{
    Task<Weather> GetCurrentWeatherAsync(WeatherLocation location, CancellationToken cancellationToken = default);
}
