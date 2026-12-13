using DigitalDashboard.Models;
using System.Threading;
using System.Threading.Tasks;

namespace DigitalDashboard.Services;

public interface IGarminService
{
    Task<GarminFitness> GetFitnessAsync(CancellationToken cancellationToken = default);
}
