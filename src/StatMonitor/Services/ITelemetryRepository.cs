using StatMonitor.Models;

namespace StatMonitor.Services;

public interface ITelemetryRepository : IDisposable
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task AppendAsync(SystemSnapshot snapshot, CancellationToken cancellationToken = default);
    Task<int> PruneAsync(TimeSpan retention, CancellationToken cancellationToken = default);
    Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default);
    Task<bool> RecoverAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TelemetrySampleSummary>> LoadRecentAsync(
        DateTime since,
        int limit = 500,
        CancellationToken cancellationToken = default);
    Task<int> GetSampleCountAsync(CancellationToken cancellationToken = default);
}
