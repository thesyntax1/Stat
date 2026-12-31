namespace StatMonitor.Models;

public sealed record SystemSnapshot(
    DateTime Timestamp,
    CpuSnapshot Cpu,
    MemorySnapshot Memory,
    IReadOnlyList<DiskSnapshot> Disks,
    IReadOnlyList<SensorReading> Sensors,
    IReadOnlyList<ProcessSnapshot> Processes,
    IReadOnlyList<string> Warnings)
{
    public IReadOnlyList<NetworkSnapshot> Networks { get; init; } = Array.Empty<NetworkSnapshot>();
    public IReadOnlyList<NetworkConnectionSnapshot> Connections { get; init; } = Array.Empty<NetworkConnectionSnapshot>();
    public SystemInfoSnapshot? SystemInfo { get; init; }
    public IReadOnlyList<ProviderHealthSnapshot> ProviderHealth { get; init; } = Array.Empty<ProviderHealthSnapshot>();
}
