using System.Diagnostics;
using StatMonitor.Telemetry;

namespace StatMonitor.Services;

/// <summary>
/// Executes one provider with timeout, cancellation, retry and health tracking.
/// The executor is independent from WMI so its behavior can be unit tested.
/// </summary>
public sealed class TelemetryProviderExecutor
{
    private readonly ProviderHealthTracker _healthTracker;
    private TelemetryProviderOptions _options;

    public TelemetryProviderExecutor(
        ProviderHealthTracker healthTracker,
        TelemetryProviderOptions options)
    {
        _healthTracker = healthTracker ?? throw new ArgumentNullException(nameof(healthTracker));
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Normalized();
    }

    public void Configure(TelemetryProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Normalized();
    }

    public async Task<T> ExecuteAsync<T>(
        ITelemetryProvider<T> provider,
        ICollection<string> warnings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(warnings);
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
                if (value is null)
                {
                    throw new InvalidOperationException($"Provider {provider.Name} returned null.");
                }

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

                // Do not start a second operation while a timed-out provider is
                // still running. Immediate failures are safe to retry.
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
