namespace StatMonitor.Telemetry;

/// <summary>
/// Controls isolation and retry behavior for each telemetry provider.
/// </summary>
public sealed class TelemetryProviderOptions
{
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
    public int RetryCount { get; set; } = 1;
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    public TelemetryProviderOptions Normalized()
    {
        return new TelemetryProviderOptions
        {
            Timeout = TimeSpan.FromSeconds(Math.Clamp(Timeout.TotalSeconds, 1, 60)),
            RetryCount = Math.Clamp(RetryCount, 0, 3),
            RetryDelay = TimeSpan.FromSeconds(Math.Clamp(RetryDelay.TotalSeconds, 0, 5))
        };
    }
}
