namespace StatMonitor.Telemetry;

/// <summary>
/// Reads one independent telemetry source. Implementations must not throw for
/// optional partial data; they can add warnings to the supplied collection.
/// Fatal provider errors are isolated by WmiSystemMonitor.
/// </summary>
public interface ITelemetryProvider<T>
{
    string Name { get; }

    T Read(CancellationToken cancellationToken, ICollection<string> warnings);

    T CreateFallback();
}
