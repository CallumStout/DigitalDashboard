using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DigitalDashboard.Models;

namespace DigitalDashboard.Services;

public interface ICalendarService
{
    Task<IReadOnlyList<CalendarEventModel>> GetUpcomingEventsAsync(CancellationToken cancellationToken = default);
}
