using System.Globalization;
using System.Diagnostics;
using System.Management;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class ProcessTelemetryProvider : ITelemetryProvider<IReadOnlyList<ProcessSnapshot>>
{
    public string Name => "Processes";

    public IReadOnlyList<ProcessSnapshot> CreateFallback()
    {
        return Array.Empty<ProcessSnapshot>();
    }

    public IReadOnlyList<ProcessSnapshot> Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cpuById = ReadProcessCpu(cancellationToken, warnings);
        var processes = new List<ProcessSnapshot>();
        var processorCount = Math.Max(1, Environment.ProcessorCount);

        using var searcher = new ManagementObjectSearcher(
            "SELECT Name, ProcessId, WorkingSetSize, CommandLine, ExecutablePath, ParentProcessId, ThreadCount, Priority, CreationDate FROM Win32_Process");
        using var results = searcher.Get();

        foreach (ManagementObject item in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (item)
            {
                int id;
                try
                {
                    id = Convert.ToInt32(WmiValue.GetProperty(item, "ProcessId"), CultureInfo.InvariantCulture);
                }
                catch
                {
                    continue;
                }

                var rawCpu = cpuById.TryGetValue(id, out var value) ? value : 0;
                var normalizedCpu = Math.Clamp(rawCpu / processorCount, 0, 100);
                var startTime = WmiValue.DateTimeValue(item, "CreationDate");
                bool? isBackground = null;
                try
                {
                    using var process = Process.GetProcessById(id);
                    isBackground = process.MainWindowHandle == IntPtr.Zero;
                }
                catch
                {
                    // Protected or exited processes remain explicitly unknown.
                }

                processes.Add(new ProcessSnapshot(
                    WmiValue.StringValue(item, "Name", "Bilinmeyen süreç"),
                    id,
                    normalizedCpu,
                    Math.Max(0, WmiValue.LongValue(item, "WorkingSetSize")),
                    "Running")
                {
                    CommandLine = WmiValue.StringValue(item, "CommandLine"),
                    ExecutablePath = WmiValue.StringValue(item, "ExecutablePath"),
                    ParentProcessId = (int)WmiValue.DoubleValue(item, "ParentProcessId"),
                    ThreadCount = (int)WmiValue.DoubleValue(item, "ThreadCount"),
                    Priority = (int)WmiValue.DoubleValue(item, "Priority"),
                    StartTime = startTime == default ? (DateTime?)null : startTime,
                    IsBackground = isBackground
                });
            }
        }

        return processes
            .OrderByDescending(process => process.CpuPercent)
            .ThenByDescending(process => process.MemoryBytes)
            .ToList();
    }

    private static Dictionary<int, double> ReadProcessCpu(
        CancellationToken cancellationToken,
        ICollection<string> warnings)
    {
        var readings = new Dictionary<int, double>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT IDProcess, PercentProcessorTime FROM Win32_PerfFormattedData_PerfProc_Process");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    int id;
                    try
                    {
                        id = Convert.ToInt32(WmiValue.GetProperty(item, "IDProcess"), CultureInfo.InvariantCulture);
                    }
                    catch
                    {
                        continue;
                    }

                    var value = WmiValue.DoubleValue(item, "PercentProcessorTime");
                    if (!double.IsNaN(value) && !double.IsInfinity(value))
                    {
                        readings[id] = Math.Max(0, value);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            warnings.Add($"Process CPU: {ex.Message}");
        }

        return readings;
    }
}
