using StatMonitor.Models;
using StatMonitor.Telemetry;

namespace StatMonitor.Services;

/// <summary>
/// Coordinates independent telemetry providers. A slow or failing provider is
/// isolated from the rest of the snapshot and is reported in ProviderHealth.
/// </summary>
public sealed class WmiSystemMonitor : ISystemMonitor
{
    private readonly ITelemetryProvider<CpuSnapshot> _cpuProvider;
    private readonly ITelemetryProvider<MemorySnapshot> _memoryProvider;
    private readonly ITelemetryProvider<IReadOnlyList<DiskSnapshot>> _diskProvider;
    private readonly ITelemetryProvider<IReadOnlyList<SensorReading>> _sensorProvider;
    private readonly ITelemetryProvider<IReadOnlyList<NetworkSnapshot>> _networkProvider;
    private readonly ITelemetryProvider<IReadOnlyList<ProcessSnapshot>> _processProvider;
    private readonly ITelemetryProvider<SystemInfoSnapshot> _systemInfoProvider;
    private readonly ProviderHealthTracker _healthTracker = new();
    private readonly TelemetryProviderExecutor _executor;

    public WmiSystemMonitor()
        : this(new TelemetryProviderOptions())
    {
    }

    public WmiSystemMonitor(TelemetryProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _executor = new TelemetryProviderExecutor(_healthTracker, options);
        _cpuProvider = new CpuTelemetryProvider();
        _memoryProvider = new MemoryTelemetryProvider();
        _diskProvider = new DiskTelemetryProvider();
        _sensorProvider = new SensorTelemetryProvider();
        _networkProvider = new NetworkTelemetryProvider();
        _processProvider = new ProcessTelemetryProvider();
        _systemInfoProvider = new SystemInfoTelemetryProvider();
    }

    public void Configure(TelemetryProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _executor.Configure(options);
    }

    public Task<SystemSnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        return ReadSnapshotAsync(cancellationToken);
    }

    private async Task<SystemSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        var warnings = new List<string>();

        var cpu = await _executor.ExecuteAsync(_cpuProvider, warnings, cancellationToken).ConfigureAwait(false);
        var memory = await _executor.ExecuteAsync(_memoryProvider, warnings, cancellationToken).ConfigureAwait(false);
        var disks = await _executor.ExecuteAsync(_diskProvider, warnings, cancellationToken).ConfigureAwait(false);
        var sensors = await _executor.ExecuteAsync(_sensorProvider, warnings, cancellationToken).ConfigureAwait(false);
        var networks = await _executor.ExecuteAsync(_networkProvider, warnings, cancellationToken).ConfigureAwait(false);
        var processes = await _executor.ExecuteAsync(_processProvider, warnings, cancellationToken).ConfigureAwait(false);
        var connectionProvider = new ConnectionTelemetryProvider(processes);
        var connections = await _executor.ExecuteAsync(connectionProvider, warnings, cancellationToken).ConfigureAwait(false);
        var systemInfo = await _executor.ExecuteAsync(_systemInfoProvider, warnings, cancellationToken).ConfigureAwait(false);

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
            SystemInfo = systemInfo,
            ProviderHealth = _healthTracker.Snapshot()
        };
    }
}
