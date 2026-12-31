using System.Management;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class MemoryTelemetryProvider : ITelemetryProvider<MemorySnapshot>
{
    public string Name => "Memory";

    public MemorySnapshot CreateFallback()
    {
        return new MemorySnapshot(0, 0, 0);
    }

    public MemorySnapshot Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var searcher = new ManagementObjectSearcher(
            "SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
        using var results = searcher.Get();

        foreach (ManagementObject item in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (item)
            {
                // Win32_OperatingSystem reports these values in kilobytes.
                var totalKb = Math.Max(0, WmiValue.LongValue(item, "TotalVisibleMemorySize"));
                var freeKb = Math.Clamp(WmiValue.LongValue(item, "FreePhysicalMemory"), 0, totalKb);
                if (totalKb <= 0)
                {
                    throw new InvalidOperationException("Win32_OperatingSystem returned no physical memory.");
                }

                var usedKb = Math.Max(0, totalKb - freeKb);
                return new MemorySnapshot(
                    usedKb * 1024,
                    totalKb * 1024,
                    freeKb * 1024);
            }
        }

        throw new InvalidOperationException("Win32_OperatingSystem returned no memory row.");
    }
}
