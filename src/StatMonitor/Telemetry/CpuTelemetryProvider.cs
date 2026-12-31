using System.Globalization;
using System.Management;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class CpuTelemetryProvider : ITelemetryProvider<CpuSnapshot>
{
    public string Name => "CPU";

    public CpuSnapshot CreateFallback()
    {
        return new CpuSnapshot(0, 0, Environment.ProcessorCount);
    }

    public CpuSnapshot Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var processorLoads = new List<double>();
        var frequencies = new List<double>();

        using (var searcher = new ManagementObjectSearcher(
                   "SELECT LoadPercentage, CurrentClockSpeed, MaxClockSpeed FROM Win32_Processor"))
        using (var results = searcher.Get())
        {
            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    var load = WmiValue.DoubleValue(item, "LoadPercentage");
                    if (IsFinite(load))
                    {
                        processorLoads.Add(Math.Clamp(load, 0, 100));
                    }

                    var current = WmiValue.DoubleValue(item, "CurrentClockSpeed");
                    var maximum = WmiValue.DoubleValue(item, "MaxClockSpeed");
                    var frequency = current > 0 ? current : maximum;
                    if (IsFinite(frequency) && frequency > 0)
                    {
                        frequencies.Add(frequency);
                    }
                }
            }
        }

        var totalLoad = processorLoads.Count == 0 ? 0 : processorLoads.Average();
        var hasTotalCounter = false;
        var coreLoads = new SortedDictionary<int, double>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PercentProcessorTime FROM Win32_PerfFormattedData_PerfProc_Processor");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    var name = WmiValue.StringValue(item, "Name");
                    var value = WmiValue.DoubleValue(item, "PercentProcessorTime");
                    if (!IsFinite(value))
                    {
                        continue;
                    }

                    value = Math.Clamp(value, 0, 100);
                    if (name == "_Total")
                    {
                        totalLoad = value;
                        hasTotalCounter = true;
                    }
                    else if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var coreIndex))
                    {
                        coreLoads[coreIndex] = value;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Win32_Processor remains a safe fallback for the total load.
        }

        if (!hasTotalCounter && coreLoads.Count > 0)
        {
            totalLoad = coreLoads.Values.Average();
        }

        var cores = coreLoads
            .Select(pair => new CoreSnapshot(pair.Key, pair.Value))
            .ToArray();
        var coreCount = cores.Length > 0
            ? cores.Length
            : Math.Max(1, Environment.ProcessorCount);

        cancellationToken.ThrowIfCancellationRequested();
        return new CpuSnapshot(
            Math.Clamp(totalLoad, 0, 100),
            frequencies.Count == 0 ? 0 : frequencies.Max(),
            coreCount)
        {
            Cores = cores
        };
    }

    private static bool IsFinite(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
