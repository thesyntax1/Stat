namespace StatMonitor.Models;

public sealed record TelemetrySampleSummary(
    DateTime Timestamp,
    string ComputerName,
    double CpuPercent,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    int ProcessCount,
    int ConnectionCount,
    IReadOnlyList<string> Warnings,
    bool IsComplete)
{
    public double MemoryUsedPercent => MemoryTotalBytes <= 0
        ? 0
        : Math.Clamp(MemoryUsedBytes * 100.0 / MemoryTotalBytes, 0, 100);
}
