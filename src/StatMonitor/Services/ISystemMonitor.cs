using StatMonitor.Models;

namespace StatMonitor.Services;

public interface ISystemMonitor
{
    Task<SystemSnapshot> ReadAsync(CancellationToken cancellationToken = default);
}
