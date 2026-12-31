namespace StatMonitor.Models;

public sealed record CpuSnapshot(
    double LoadPercent,
    double FrequencyMHz,
    int CoreCount)
{
    public IReadOnlyList<CoreSnapshot> Cores { get; init; } = Array.Empty<CoreSnapshot>();
}
