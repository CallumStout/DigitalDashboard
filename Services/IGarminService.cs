using System.Threading;
using System.Threading.Tasks;
using DigitalDashboard.Models;

namespace DigitalDashboard.Services;

public interface IGarminService
{
    Task<GarminFitness> GetFitnessAsync(CancellationToken cancellationToken = default);
}
