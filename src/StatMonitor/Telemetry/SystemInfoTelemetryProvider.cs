using System.Management;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class SystemInfoTelemetryProvider : ITelemetryProvider<SystemInfoSnapshot>
{
    private SystemInfoSnapshot? _cached;
    private string? _lastError;

    public string Name => "System information";

    public SystemInfoSnapshot CreateFallback()
    {
        return new SystemInfoSnapshot(
            Environment.MachineName,
            string.Empty,
            string.Empty,
            Environment.OSVersion.ToString(),
            "N/A",
            default)
        {
            Architecture = "N/A",
            OsVersion = "N/A",
            BuildNumber = "N/A",
            LogicalProcessorCount = Environment.ProcessorCount
        };
    }

    public SystemInfoSnapshot Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_cached is not null)
        {
            return _cached;
        }

        if (_lastError is not null)
        {
            throw new InvalidOperationException(_lastError);
        }

        try
        {
            _cached = ReadSystemInfo(cancellationToken);
            return _cached;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _lastError = ex.Message;
            throw;
        }
    }

    private static SystemInfoSnapshot ReadSystemInfo(CancellationToken cancellationToken)
    {
        var computerName = Environment.MachineName;
        var manufacturer = string.Empty;
        var model = string.Empty;
        var operatingSystem = Environment.OSVersion.ToString();
        var processorName = "N/A";
        var lastBootTime = default(DateTime);
        var architecture = "N/A";
        var osVersion = "N/A";
        var buildNumber = "N/A";
        var totalPhysicalMemory = 0L;
        var logicalProcessorCount = Environment.ProcessorCount;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Manufacturer, Model, TotalPhysicalMemory, NumberOfLogicalProcessors FROM Win32_ComputerSystem");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    computerName = WmiValue.StringValue(item, "Name", computerName);
                    manufacturer = WmiValue.StringValue(item, "Manufacturer");
                    model = WmiValue.StringValue(item, "Model");
                    totalPhysicalMemory = WmiValue.LongValue(item, "TotalPhysicalMemory");
                    var logicalProcessors = (int)WmiValue.DoubleValue(item, "NumberOfLogicalProcessors");
                    if (logicalProcessors > 0)
                    {
                        logicalProcessorCount = logicalProcessors;
                    }

                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Environment.MachineName remains available as a fallback.
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Caption, LastBootUpTime, OSArchitecture, Version, BuildNumber FROM Win32_OperatingSystem");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    operatingSystem = WmiValue.StringValue(item, "Caption", operatingSystem);
                    lastBootTime = WmiValue.DateTimeValue(item, "LastBootUpTime");
                    architecture = WmiValue.StringValue(item, "OSArchitecture", architecture);
                    osVersion = WmiValue.StringValue(item, "Version", osVersion);
                    buildNumber = WmiValue.StringValue(item, "BuildNumber", buildNumber);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // The .NET OS version remains available as a fallback.
        }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (item)
                {
                    processorName = WmiValue.StringValue(item, "Name", processorName);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Processor name is optional system information.
        }

        return new SystemInfoSnapshot(
            computerName,
            manufacturer,
            model,
            operatingSystem,
            processorName,
            lastBootTime)
        {
            Architecture = architecture,
            OsVersion = osVersion,
            BuildNumber = buildNumber,
            TotalPhysicalMemoryBytes = totalPhysicalMemory,
            LogicalProcessorCount = logicalProcessorCount
        };
    }
}
