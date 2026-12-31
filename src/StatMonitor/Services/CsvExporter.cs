using System.Globalization;
using System.IO;
using System.Text;
using StatMonitor.Models;

namespace StatMonitor.Services;

public static class CsvExporter
{
    private const string SnapshotHeader =
        "Timestamp;RecordType;Name;CpuPercent;MemoryBytes;TotalBytes;FreeBytes;UsedPercent;" +
        "ReadBytesPerSecond;WriteBytesPerSecond;LinkSpeedMbps;PacketsReceivedPerSecond;" +
        "PacketsSentPerSecond;SensorValue;SensorUnit";

    public static void ExportSnapshot(string path, SystemSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(snapshot);

        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine(SnapshotHeader);

        WriteSnapshotRow(
            writer,
            snapshot.Timestamp,
            "System",
            "CPU / RAM",
            cpuPercent: snapshot.Cpu.LoadPercent,
            memoryBytes: snapshot.Memory.UsedBytes,
            totalBytes: snapshot.Memory.TotalBytes,
            freeBytes: snapshot.Memory.AvailableBytes,
            usedPercent: snapshot.Memory.UsedPercent);

        foreach (var core in snapshot.Cpu.Cores)
        {
            WriteSnapshotRow(
                writer,
                snapshot.Timestamp,
                "Core",
                core.Name,
                cpuPercent: core.LoadPercent);
        }

        foreach (var disk in snapshot.Disks)
        {
            WriteSnapshotRow(
                writer,
                snapshot.Timestamp,
                "Disk",
                disk.DisplayName,
                totalBytes: disk.TotalBytes,
                freeBytes: disk.FreeBytes,
                usedPercent: disk.UsedPercent,
                readBytesPerSecond: disk.ReadBytesPerSecond,
                writeBytesPerSecond: disk.WriteBytesPerSecond);
        }

        foreach (var network in snapshot.Networks)
        {
            WriteSnapshotRow(
                writer,
                snapshot.Timestamp,
                "Network",
                network.Name,
                readBytesPerSecond: network.ReceivedBytesPerSecond,
                writeBytesPerSecond: network.SentBytesPerSecond,
                linkSpeedMbps: network.LinkSpeedMbps,
                packetsReceivedPerSecond: network.PacketsReceivedPerSecond,
                packetsSentPerSecond: network.PacketsSentPerSecond);
        }

        foreach (var process in snapshot.Processes)
        {
            WriteSnapshotRow(
                writer,
                snapshot.Timestamp,
                "Process",
                process.Name,
                cpuPercent: process.CpuPercent,
                memoryBytes: process.MemoryBytes);
        }

        foreach (var sensor in snapshot.Sensors)
        {
            WriteSnapshotRow(
                writer,
                snapshot.Timestamp,
                "Sensor",
                $"{sensor.Name} ({sensor.Category})",
                sensorValue: sensor.IsAvailable ? (double?)sensor.Value : null,
                sensorUnit: sensor.Unit);
        }
    }

    public static void ExportConnections(
        string path,
        IEnumerable<NetworkConnectionSnapshot> connections)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(connections);

        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine("Protocol;LocalEndpoint;RemoteEndpoint;State;Kind;ProcessName;ProcessId");
        foreach (var connection in connections)
        {
            writer.WriteLine(string.Join(";",
                Csv(connection.Protocol),
                Csv(connection.LocalEndpoint),
                Csv(connection.RemoteEndpoint),
                Csv(connection.State),
                Csv(connection.Kind),
                Csv(connection.ProcessName),
                Csv(connection.ProcessId)));
        }
    }

    public static void ExportProcesses(
        string path,
        IEnumerable<ProcessSnapshot> processes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(processes);

        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine("Name;ProcessId;CpuPercent;MemoryBytes;Status;ProcessKind;CommandLine;ExecutablePath;ParentProcessId;ThreadCount;Priority;StartTime");
        foreach (var process in processes)
        {
            writer.WriteLine(string.Join(";",
                Csv(process.Name),
                Csv(process.Id),
                Csv(process.CpuPercent),
                Csv(process.MemoryBytes),
                Csv(process.Status),
                Csv(process.ProcessKind),
                Csv(process.CommandLine),
                Csv(process.ExecutablePath),
                Csv(process.ParentProcessId),
                Csv(process.ThreadCount),
                Csv(process.Priority),
                Csv(process.StartTime)));
        }
    }

    public static void ExportAlerts(string path, IEnumerable<AlertEntry> alerts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(alerts);

        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine("Timestamp;Severity;Message");
        foreach (var alert in alerts)
        {
            writer.WriteLine(string.Join(";", Csv(alert.Timestamp), Csv(alert.Severity), Csv(alert.Message)));
        }
    }

    private static void WriteSnapshotRow(
        StreamWriter writer,
        DateTime timestamp,
        string recordType,
        string name,
        double? cpuPercent = null,
        long? memoryBytes = null,
        long? totalBytes = null,
        long? freeBytes = null,
        double? usedPercent = null,
        double? readBytesPerSecond = null,
        double? writeBytesPerSecond = null,
        double? linkSpeedMbps = null,
        double? packetsReceivedPerSecond = null,
        double? packetsSentPerSecond = null,
        double? sensorValue = null,
        string? sensorUnit = null)
    {
        writer.WriteLine(string.Join(";",
            Csv(timestamp),
            Csv(recordType),
            Csv(name),
            Csv(cpuPercent),
            Csv(memoryBytes),
            Csv(totalBytes),
            Csv(freeBytes),
            Csv(usedPercent),
            Csv(readBytesPerSecond),
            Csv(writeBytesPerSecond),
            Csv(linkSpeedMbps),
            Csv(packetsReceivedPerSecond),
            Csv(packetsSentPerSecond),
            Csv(sensorValue),
            Csv(sensorUnit)));
    }

    private static string Csv(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty
        };

        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
