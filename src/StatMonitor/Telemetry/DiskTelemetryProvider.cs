using System.Management;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class DiskTelemetryProvider : ITelemetryProvider<IReadOnlyList<DiskSnapshot>>
{
    public string Name => "Disk";

    public IReadOnlyList<DiskSnapshot> CreateFallback()
    {
        return Array.Empty<DiskSnapshot>();
    }

    public IReadOnlyList<DiskSnapshot> Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var io = ReadDiskIo(cancellationToken, warnings);
        var disks = new List<DiskSnapshot>();

        using var searcher = new ManagementObjectSearcher(
            "SELECT DeviceID, VolumeName, FileSystem, Size, FreeSpace, DriveType FROM Win32_LogicalDisk WHERE Size > 0");
        using var results = searcher.Get();

        foreach (ManagementObject item in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (item)
            {
                var driveType = (int)WmiValue.DoubleValue(item, "DriveType");
                if (driveType != 2 && driveType != 3 && driveType != 4)
                {
                    continue;
                }

                var totalBytes = Math.Max(0, WmiValue.LongValue(item, "Size"));
                if (totalBytes <= 0)
                {
                    continue;
                }

                var deviceId = WmiValue.StringValue(item, "DeviceID");
                var name = WmiValue.StringValue(item, "VolumeName");
                var fileSystem = WmiValue.StringValue(item, "FileSystem");
                var freeBytes = Math.Clamp(WmiValue.LongValue(item, "FreeSpace"), 0, totalBytes);
                io.TryGetValue(deviceId.TrimEnd(':'), out var ioReading);

                disks.Add(new DiskSnapshot(
                    deviceId,
                    name,
                    fileSystem,
                    totalBytes,
                    freeBytes,
                    ioReading.Read,
                    ioReading.Write));
            }
        }

        return disks.OrderBy(disk => disk.DeviceId).ToList();
    }

    private static Dictionary<string, DiskIo> ReadDiskIo(
        CancellationToken cancellationToken,
        ICollection<string> warnings)
    {
        var readings = new Dictionary<string, DiskIo>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, ReadBytesPersec, WriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_LogicalDisk");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    var name = WmiValue.StringValue(item, "Name").TrimEnd(':');
                    if (name.Length == 0 || name == "_Total")
                    {
                        continue;
                    }

                    readings[name] = new DiskIo(
                        Math.Max(0, WmiValue.DoubleValue(item, "ReadBytesPersec")),
                        Math.Max(0, WmiValue.DoubleValue(item, "WriteBytesPersec")));
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            warnings.Add($"Disk I/O: {ex.Message}");
        }

        return readings;
    }

    private readonly record struct DiskIo(double Read, double Write);
}
