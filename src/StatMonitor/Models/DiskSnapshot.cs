namespace StatMonitor.Models;

public sealed record DiskSnapshot(
    string DeviceId,
    string Name,
    string FileSystem,
    long TotalBytes,
    long FreeBytes,
    double ReadBytesPerSecond,
    double WriteBytesPerSecond)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);

    public double UsedPercent => TotalBytes <= 0
        ? 0
        : Math.Clamp(UsedBytes * 100.0 / TotalBytes, 0, 100);

    public string DisplayName => string.IsNullOrWhiteSpace(Name)
        ? DeviceId
        : $"{DeviceId} · {Name}";
}
