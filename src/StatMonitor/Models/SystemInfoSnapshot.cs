namespace StatMonitor.Models;

public sealed record SystemInfoSnapshot(
    string ComputerName,
    string Manufacturer,
    string Model,
    string OperatingSystem,
    string ProcessorName,
    DateTime LastBootTime)
{
    public string Architecture { get; init; } = "N/A";
    public string OsVersion { get; init; } = "N/A";
    public string BuildNumber { get; init; } = "N/A";
    public long TotalPhysicalMemoryBytes { get; init; }
    public int LogicalProcessorCount { get; init; }

    public string DeviceText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Manufacturer) && string.IsNullOrWhiteSpace(Model))
            {
                return "N/A";
            }

            return $"{Manufacturer} {Model}".Trim();
        }
    }
}
