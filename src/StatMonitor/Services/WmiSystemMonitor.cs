using System.Diagnostics;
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
    private TelemetryProviderOptions _options;

    public WmiSystemMonitor()
        : this(new TelemetryProviderOptions())
    {
    }

    public WmiSystemMonitor(TelemetryProviderOptions options)
    {
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Normalized();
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
        _options = options.Normalized();
    }

    public Task<SystemSnapshot> ReadAsync(CancellationToken cancellationToken = default)
    {
        return ReadSnapshotAsync(cancellationToken);
    }

    private async Task<SystemSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken)
    {
        var warnings = new List<string>();

        var cpu = await ReadProviderAsync(_cpuProvider, warnings, cancellationToken).ConfigureAwait(false);
        var memory = await ReadProviderAsync(_memoryProvider, warnings, cancellationToken).ConfigureAwait(false);
        var disks = await ReadProviderAsync(_diskProvider, warnings, cancellationToken).ConfigureAwait(false);
        var sensors = await ReadProviderAsync(_sensorProvider, warnings, cancellationToken).ConfigureAwait(false);
        var networks = await ReadProviderAsync(_networkProvider, warnings, cancellationToken).ConfigureAwait(false);
        var processes = await ReadProviderAsync(_processProvider, warnings, cancellationToken).ConfigureAwait(false);
        var connectionProvider = new ConnectionTelemetryProvider(processes);
        var connections = await ReadProviderAsync(connectionProvider, warnings, cancellationToken).ConfigureAwait(false);
        var systemInfo = await ReadProviderAsync(_systemInfoProvider, warnings, cancellationToken).ConfigureAwait(false);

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

    private async Task<T> ReadProviderAsync<T>(
        ITelemetryProvider<T> provider,
        ICollection<string> warnings,
        CancellationToken cancellationToken)
    {
        var options = _options;
        var attempts = options.RetryCount + 1;

        for (var attempt = 0; attempt < attempts; attempt++)
        {
            var stopwatch = Stopwatch.StartNew();
            var attemptWarnings = new List<string>();
            Task<T>? pendingTask = null;
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(options.Timeout);

            try
            {
                pendingTask = Task.Run(() =>
                {
                    attemptCts.Token.ThrowIfCancellationRequested();
                    return provider.Read(attemptCts.Token, attemptWarnings);
                }, attemptCts.Token);

                var value = await pendingTask.WaitAsync(options.Timeout, cancellationToken).ConfigureAwait(false);
                foreach (var warning in attemptWarnings)
                {
                    warnings.Add(warning);
                }

                stopwatch.Stop();
                _healthTracker.RecordSuccess(provider.Name, stopwatch.Elapsed);
                return value;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                attemptCts.Cancel();
                throw;
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                attemptCts.Cancel();
                if (pendingTask is not null && !pendingTask.IsCompleted)
                {
                    ObserveFault(pendingTask);
                }

                // Do not start a second WMI/netstat operation while the timed-out
                // operation is still running. Immediate failures are retryable.
                var canRetry = attempt + 1 < attempts
                    && (pendingTask is null || pendingTask.IsCompleted);
                if (canRetry)
                {
                    if (options.RetryDelay > TimeSpan.Zero)
                    {
                        await Task.Delay(options.RetryDelay, cancellationToken).ConfigureAwait(false);
                    }

                    continue;
                }

                var message = ex is TimeoutException or OperationCanceledException
                    ? $"zaman aşımı ({options.Timeout.TotalSeconds:0} sn)"
                    : ex.Message;
                warnings.Add($"{provider.Name}: {message}");
                _healthTracker.RecordFailure(provider.Name, message, stopwatch.Elapsed);
                return provider.CreateFallback();
            }
        }

        throw new InvalidOperationException($"Provider {provider.Name} could not be read.");
    }

    private static void ObserveFault(Task task)
    {
        _ = task.ContinueWith(
            completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }
}
