using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;
using StatMonitor.Models;

namespace StatMonitor.Services;

/// <summary>
/// Reads Windows telemetry through WMI. WMI class and property names are invariant,
/// so the provider does not depend on the language of the Windows installation.
/// </summary>
public sealed class WmiSystemMonitor : ISystemMonitor
{
    private static readonly Regex NetstatLineRegex = new(
        @"^\s*(?<protocol>TCP|UDP)\s+(?<local>\S+)\s+(?<remote>\S+)(?:\s+(?<state>\S+))?\s+(?<pid>\d+)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private SystemInfoSnapshot? _systemInfo;
    private bool _systemInfoAttempted;

    public async Task<SystemSnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() => ReadSnapshot(cancellationToken), cancellationToken);
    }

    private SystemSnapshot ReadSnapshot(CancellationToken cancellationToken)
    {
        var warnings = new List<string>();

        var cpu = TryRead(
            "CPU",
            ReadCpu,
            new CpuSnapshot(0, 0, Environment.ProcessorCount),
            warnings);
        cancellationToken.ThrowIfCancellationRequested();

        var memory = TryRead(
            "Memory",
            ReadMemory,
            new MemorySnapshot(0, 0, 0),
            warnings);
        cancellationToken.ThrowIfCancellationRequested();

        var disks = TryRead(
            "Disk",
            () => ReadDisks(warnings),
            new List<DiskSnapshot>(),
            warnings);
        cancellationToken.ThrowIfCancellationRequested();

        var sensors = TryRead(
            "Temperature",
            () => ReadSensors(warnings),
            new List<SensorReading>
            {
                new("Temperature", double.NaN, "°C", "Hardware", false)
            },
            warnings);
        cancellationToken.ThrowIfCancellationRequested();

        var networks = TryRead(
            "Network",
            () => ReadNetworks(warnings),
            new List<NetworkSnapshot>(),
            warnings);
        cancellationToken.ThrowIfCancellationRequested();

        var processes = TryRead(
            "Processes",
            () => ReadProcesses(warnings),
            new List<ProcessSnapshot>(),
            warnings);

        var connections = TryRead(
            "Connections",
            () => ReadNetworkConnections(processes),
            new List<NetworkConnectionSnapshot>(),
            warnings);

        EnsureSystemInfo(warnings);

        return new SystemSnapshot(
            DateTime.Now,
            cpu,
            memory,
            disks,
            sensors,
            processes,
            warnings)
        {
            Networks = networks,
            Connections = connections,
            SystemInfo = _systemInfo
        };
    }

    private void EnsureSystemInfo(ICollection<string> warnings)
    {
        if (_systemInfoAttempted)
        {
            return;
        }

        _systemInfoAttempted = true;
        try
        {
            _systemInfo = ReadSystemInfo();
        }
        catch (Exception ex)
        {
            warnings.Add($"System information: {ex.Message}");
            _systemInfo = new SystemInfoSnapshot(
                Environment.MachineName,
                string.Empty,
                string.Empty,
                Environment.OSVersion.ToString(),
                "N/A",
                default);
        }
    }

    private static SystemInfoSnapshot ReadSystemInfo()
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
                using (item)
                {
                    computerName = StringValue(item, "Name", computerName);
                    manufacturer = StringValue(item, "Manufacturer");
                    model = StringValue(item, "Model");
                    totalPhysicalMemory = LongValue(item, "TotalPhysicalMemory");
                    var logicalProcessors = (int)DoubleValue(item, "NumberOfLogicalProcessors");
                    if (logicalProcessors > 0)
                    {
                        logicalProcessorCount = logicalProcessors;
                    }

                    break;
                }
            }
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
                using (item)
                {
                    operatingSystem = StringValue(item, "Caption", operatingSystem);
                    lastBootTime = DateTimeValue(item, "LastBootUpTime");
                    architecture = StringValue(item, "OSArchitecture", architecture);
                    osVersion = StringValue(item, "Version", osVersion);
                    buildNumber = StringValue(item, "BuildNumber", buildNumber);
                    break;
                }
            }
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
                using (item)
                {
                    processorName = StringValue(item, "Name", processorName);
                    break;
                }
            }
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

    private static T TryRead<T>(
        string name,
        Func<T> reader,
        T fallback,
        ICollection<string> warnings)
    {
        try
        {
            return reader();
        }
        catch (Exception ex)
        {
            // A single unavailable WMI provider must not take down the whole dashboard.
            warnings.Add($"{name}: {ex.Message}");
            return fallback;
        }
    }

    private static CpuSnapshot ReadCpu()
    {
        var processorLoads = new List<double>();
        var frequencies = new List<double>();

        using (var searcher = new ManagementObjectSearcher(
                   "SELECT LoadPercentage, CurrentClockSpeed, MaxClockSpeed FROM Win32_Processor"))
        using (var results = searcher.Get())
        {
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    processorLoads.Add(Math.Clamp(DoubleValue(item, "LoadPercentage"), 0, 100));

                    var current = DoubleValue(item, "CurrentClockSpeed");
                    var maximum = DoubleValue(item, "MaxClockSpeed");
                    frequencies.Add(current > 0 ? current : maximum);
                }
            }
        }

        var totalLoad = processorLoads.Count == 0 ? 0 : processorLoads.Average();
        var hasTotalCounter = false;
        var coreLoads = new SortedDictionary<int, double>();

        // Read every logical processor, not only the _Total instance. This powers
        // the per-core heat map while retaining the more accurate total counter.
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PercentProcessorTime FROM Win32_PerfFormattedData_PerfProc_Processor");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    var name = StringValue(item, "Name");
                    var value = Math.Clamp(DoubleValue(item, "PercentProcessorTime"), 0, 100);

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
        catch
        {
            // The Win32_Processor load average above is a safe fallback.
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

        return new CpuSnapshot(
            Math.Clamp(totalLoad, 0, 100),
            frequencies.Count == 0 ? 0 : frequencies.Max(),
            coreCount)
        {
            Cores = cores
        };
    }

    private static MemorySnapshot ReadMemory()
    {
        using var searcher = new ManagementObjectSearcher(
            "SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
        using var results = searcher.Get();

        foreach (ManagementObject item in results)
        {
            using (item)
            {
                // Win32_OperatingSystem reports these values in kilobytes.
                var totalKb = LongValue(item, "TotalVisibleMemorySize");
                var freeKb = LongValue(item, "FreePhysicalMemory");
                var usedKb = Math.Max(0, totalKb - freeKb);

                return new MemorySnapshot(
                    usedKb * 1024,
                    totalKb * 1024,
                    freeKb * 1024);
            }
        }

        return new MemorySnapshot(0, 0, 0);
    }

    private static List<DiskSnapshot> ReadDisks(ICollection<string> warnings)
    {
        var io = ReadDiskIo(warnings);
        var disks = new List<DiskSnapshot>();

        using var searcher = new ManagementObjectSearcher(
            "SELECT DeviceID, VolumeName, FileSystem, Size, FreeSpace, DriveType FROM Win32_LogicalDisk WHERE Size > 0");
        using var results = searcher.Get();

        foreach (ManagementObject item in results)
        {
            using (item)
            {
                var driveType = (int)DoubleValue(item, "DriveType");
                if (driveType != 2 && driveType != 3 && driveType != 4)
                {
                    continue;
                }

                var totalBytes = LongValue(item, "Size");
                if (totalBytes <= 0)
                {
                    continue;
                }

                var deviceId = StringValue(item, "DeviceID");
                var name = StringValue(item, "VolumeName");
                var fileSystem = StringValue(item, "FileSystem");
                var freeBytes = Math.Clamp(LongValue(item, "FreeSpace"), 0, totalBytes);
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

    private static Dictionary<string, DiskIo> ReadDiskIo(ICollection<string> warnings)
    {
        var readings = new Dictionary<string, DiskIo>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, ReadBytesPersec, WriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_LogicalDisk");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    var name = StringValue(item, "Name").TrimEnd(':');
                    if (name.Length == 0 || name == "_Total")
                    {
                        continue;
                    }

                    readings[name] = new DiskIo(
                        Math.Max(0, DoubleValue(item, "ReadBytesPersec")),
                        Math.Max(0, DoubleValue(item, "WriteBytesPersec")));
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Disk I/O: {ex.Message}");
        }

        return readings;
    }

    private static List<SensorReading> ReadSensors(ICollection<string> warnings)
    {
        var readings = new List<SensorReading>();
        string? probeError = null;

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, CurrentTemperature FROM Win32_TemperatureProbe");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    var raw = DoubleValue(item, "CurrentTemperature");
                    if (raw <= 0)
                    {
                        continue;
                    }

                    // Win32_TemperatureProbe normally uses tenths of a degree C.
                    // Some drivers already expose degrees, so accept both forms.
                    var celsius = raw >= 200 ? raw / 10.0 : raw;
                    if (!IsPlausibleTemperature(celsius))
                    {
                        continue;
                    }

                    readings.Add(new SensorReading(
                        StringValue(item, "Name", "Temperature sensor"),
                        celsius,
                        "°C",
                        "Hardware"));
                }
            }
        }
        catch (Exception ex)
        {
            // Keep the error for the final fallback decision; a successful ACPI
            // reading should not make the whole dashboard look degraded.
            probeError = ex.Message;
        }

        // ACPI thermal zones are a useful fallback on systems without Win32_TemperatureProbe.
        if (readings.Count == 0)
        {
            try
            {
                var scope = new ManagementScope(@"root\wmi");
                scope.Connect();
                using var searcher = new ManagementObjectSearcher(
                    scope,
                    new SelectQuery("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"));
                using var results = searcher.Get();

                foreach (ManagementObject item in results)
                {
                    using (item)
                    {
                        var raw = DoubleValue(item, "CurrentTemperature");
                        if (raw <= 0)
                        {
                            continue;
                        }

                        // ACPI thermal zones use tenths of a Kelvin.
                        var celsius = raw / 10.0 - 273.15;
                        if (!IsPlausibleTemperature(celsius))
                        {
                            continue;
                        }

                        readings.Add(new SensorReading(
                            $"Thermal zone {readings.Count + 1}",
                            celsius,
                            "°C",
                            "ACPI"));
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Thermal zone: {ex.Message}");
            }
        }

        if (readings.Count == 0)
        {
            if (probeError is not null)
            {
                warnings.Add($"Temperature probe: {probeError}");
            }

            readings.Add(new SensorReading(
                "Temperature",
                double.NaN,
                "°C",
                "Hardware",
                false));
        }

        return readings;
    }

    private static List<NetworkSnapshot> ReadNetworks(ICollection<string> warnings)
    {
        var networks = new List<NetworkSnapshot>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, BytesReceivedPersec, BytesSentPersec, PacketsReceivedPersec, PacketsSentPersec, CurrentBandwidth FROM Win32_PerfFormattedData_Tcpip_NetworkInterface");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    var name = StringValue(item, "Name");
                    if (string.IsNullOrWhiteSpace(name) || IsExcludedNetworkAdapter(name))
                    {
                        continue;
                    }

                    var received = Math.Max(0, DoubleValue(item, "BytesReceivedPersec"));
                    var sent = Math.Max(0, DoubleValue(item, "BytesSentPersec"));
                    var linkSpeedMbps = Math.Max(0, DoubleValue(item, "CurrentBandwidth")) / 1_000_000.0;

                    // Keep capable adapters as well as adapters with current traffic.
                    if (linkSpeedMbps <= 0 && received <= 0 && sent <= 0)
                    {
                        continue;
                    }

                    networks.Add(new NetworkSnapshot(
                        name,
                        received,
                        sent,
                        Math.Max(0, DoubleValue(item, "PacketsReceivedPersec")),
                        Math.Max(0, DoubleValue(item, "PacketsSentPersec")),
                        linkSpeedMbps));
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Network: {ex.Message}");
        }

        return networks.OrderBy(network => network.Name).ToList();
    }

    private static bool IsExcludedNetworkAdapter(string name)
    {
        return name.Contains("loopback", StringComparison.OrdinalIgnoreCase)
            || name.Contains("isatap", StringComparison.OrdinalIgnoreCase)
            || name.Contains("teredo", StringComparison.OrdinalIgnoreCase);
    }

    private static List<NetworkConnectionSnapshot> ReadNetworkConnections(IReadOnlyList<ProcessSnapshot> processes)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "netstat.exe",
            Arguments = "-a -n -o",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("netstat could not be started.");
        }

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(5000))
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
                // The process may have exited between the timeout and Kill.
            }

            throw new TimeoutException("netstat did not respond within five seconds.");
        }

        var output = outputTask.GetAwaiter().GetResult();
        var error = errorTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"netstat failed: {error}");
        }

        return ParseNetstat(output, processes);
    }

    private static List<NetworkConnectionSnapshot> ParseNetstat(
        string output,
        IReadOnlyList<ProcessSnapshot> processes)
    {
        var processNames = processes
            .GroupBy(process => process.Id)
            .ToDictionary(group => group.Key, group => group.First().Name);
        var connections = new List<NetworkConnectionSnapshot>();

        foreach (var line in output.Split('\n'))
        {
            var match = NetstatLineRegex.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var protocol = match.Groups["protocol"].Value.ToUpperInvariant();
            var local = ParseEndpoint(match.Groups["local"].Value);
            var remote = ParseEndpoint(match.Groups["remote"].Value);
            var hasState = match.Groups["state"].Success;
            var isWildcardRemote = remote.Address == "*"
                || (remote.Port == 0 && (remote.Address == "0.0.0.0" || remote.Address == "::"));
            var state = hasState
                ? match.Groups["state"].Value.ToUpperInvariant()
                : protocol == "UDP"
                    ? isWildcardRemote ? "LISTENING" : "CONNECTED"
                    : "UNKNOWN";
            var processId = int.Parse(match.Groups["pid"].Value, CultureInfo.InvariantCulture);
            var isListener = state.Equals("LISTENING", StringComparison.OrdinalIgnoreCase)
                || isWildcardRemote;
            var processName = processNames.TryGetValue(processId, out var name)
                ? name
                : "Bilinmeyen süreç";

            connections.Add(new NetworkConnectionSnapshot(
                protocol,
                local.Address,
                local.Port,
                remote.Address,
                remote.Port,
                state,
                processId,
                processName,
                isListener ? "Listener" : "Connection"));
        }

        return connections
            .OrderBy(connection => connection.Protocol)
            .ThenBy(connection => connection.LocalPort)
            .ThenBy(connection => connection.ProcessId)
            .ToList();
    }

    private static Endpoint ParseEndpoint(string value)
    {
        var separator = value.LastIndexOf(':');
        if (separator < 0)
        {
            return new Endpoint(value, 0);
        }

        var address = value[..separator].Trim('[', ']');
        var port = int.TryParse(
                       value[(separator + 1)..],
                       NumberStyles.Integer,
                       CultureInfo.InvariantCulture,
                       out var parsed)
                   ? parsed
                   : 0;
        return new Endpoint(address, port);
    }

    private static List<ProcessSnapshot> ReadProcesses(ICollection<string> warnings)
    {
        var cpuById = ReadProcessCpu(warnings);
        var processes = new List<ProcessSnapshot>();
        var processorCount = Math.Max(1, Environment.ProcessorCount);

        using var searcher = new ManagementObjectSearcher(
            "SELECT Name, ProcessId, WorkingSetSize, CommandLine, ExecutablePath, ParentProcessId, ThreadCount, Priority, CreationDate FROM Win32_Process");
        using var results = searcher.Get();

        foreach (ManagementObject item in results)
        {
            using (item)
            {
                int id;
                try
                {
                    id = Convert.ToInt32(GetProperty(item, "ProcessId"), CultureInfo.InvariantCulture);
                }
                catch
                {
                    continue;
                }

                var rawCpu = cpuById.TryGetValue(id, out var value) ? value : 0;
                var normalizedCpu = Math.Clamp(rawCpu / processorCount, 0, 100);
                var startTime = DateTimeValue(item, "CreationDate");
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
                    StringValue(item, "Name", "Bilinmeyen süreç"),
                    id,
                    normalizedCpu,
                    Math.Max(0, LongValue(item, "WorkingSetSize")),
                    "Running")
                {
                    CommandLine = StringValue(item, "CommandLine"),
                    ExecutablePath = StringValue(item, "ExecutablePath"),
                    ParentProcessId = (int)DoubleValue(item, "ParentProcessId"),
                    ThreadCount = (int)DoubleValue(item, "ThreadCount"),
                    Priority = (int)DoubleValue(item, "Priority"),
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

    private static Dictionary<int, double> ReadProcessCpu(ICollection<string> warnings)
    {
        var readings = new Dictionary<int, double>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT IDProcess, PercentProcessorTime FROM Win32_PerfFormattedData_PerfProc_Process");
            using var results = searcher.Get();

            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    int id;
                    try
                    {
                        id = Convert.ToInt32(GetProperty(item, "IDProcess"), CultureInfo.InvariantCulture);
                    }
                    catch
                    {
                        continue;
                    }

                    readings[id] = Math.Max(0, DoubleValue(item, "PercentProcessorTime"));
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Process CPU: {ex.Message}");
        }

        return readings;
    }

    private static bool IsPlausibleTemperature(double value)
    {
        return !double.IsNaN(value) && !double.IsInfinity(value) && value >= -50 && value <= 200;
    }

    private static DateTime DateTimeValue(ManagementObject item, string name)
    {
        var value = GetProperty(item, name);
        if (value is DateTime dateTime)
        {
            return dateTime;
        }

        if (value is DateTimeOffset dateTimeOffset)
        {
            return dateTimeOffset.DateTime;
        }

        if (value is string text && DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            return parsed;
        }

        return default;
    }

    private static object? GetProperty(ManagementObject item, string name)
    {
        return item.Properties[name]?.Value;
    }

    private static string StringValue(ManagementObject item, string name, string fallback = "")
    {
        var value = GetProperty(item, name);
        return value is null
            ? fallback
            : Convert.ToString(value, CultureInfo.InvariantCulture) ?? fallback;
    }

    private static double DoubleValue(ManagementObject item, string name)
    {
        var value = GetProperty(item, name);
        return value is null or DBNull
            ? 0
            : Convert.ToDouble(value, CultureInfo.InvariantCulture);
    }

    private static long LongValue(ManagementObject item, string name)
    {
        var value = GetProperty(item, name);
        return value is null or DBNull
            ? 0
            : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private readonly record struct DiskIo(double Read, double Write);
    private readonly record struct Endpoint(string Address, int Port);
}
