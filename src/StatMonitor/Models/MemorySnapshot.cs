namespace StatMonitor.Models;

public sealed record MemorySnapshot(
    long UsedBytes,
    long TotalBytes,
    long AvailableBytes)
{
    public double UsedPercent => TotalBytes <= 0
        ? 0
        : Math.Clamp(UsedBytes * 100.0 / TotalBytes, 0, 100);
}
