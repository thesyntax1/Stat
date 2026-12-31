namespace StatMonitor.Models;

/// <summary>
/// Groups active connection records by protocol and numeric remote endpoint.
/// This is a presentation summary; it does not resolve host names or inspect packets.
/// </summary>
public sealed record RemoteEndpointSnapshot(
    string Protocol,
    string RemoteEndpoint,
    int ConnectionCount,
    int ProcessCount,
    string Processes,
    string States)
{
    public string ProcessSummary => string.IsNullOrWhiteSpace(Processes) ? "N/A" : Processes;
    public string StateSummary => string.IsNullOrWhiteSpace(States) ? "N/A" : States;
}
