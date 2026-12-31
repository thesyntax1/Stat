namespace StatMonitor.Models;

public sealed record NetworkConnectionSnapshot(
    string Protocol,
    string LocalAddress,
    int LocalPort,
    string RemoteAddress,
    int RemotePort,
    string State,
    int ProcessId,
    string ProcessName,
    string Kind)
{
    public string LocalEndpoint => FormatEndpoint(LocalAddress, LocalPort);

    public string RemoteEndpoint => RemoteAddress == "*" && RemotePort == 0
        ? "*:*"
        : FormatEndpoint(RemoteAddress, RemotePort);

    public bool IsListener => string.Equals(Kind, "Listener", StringComparison.OrdinalIgnoreCase);
    public bool IsEstablished => string.Equals(State, "ESTABLISHED", StringComparison.OrdinalIgnoreCase);
    public bool IsUnknownProcess => ProcessId <= 0
        || string.IsNullOrWhiteSpace(ProcessName)
        || string.Equals(ProcessName, "Bilinmeyen süreç", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ProcessName, "Unknown process", StringComparison.OrdinalIgnoreCase);
    public string KindText => IsListener ? "Dinleme portu" : "Aktif bağlantı";
    public string ProcessLabel => $"{ProcessName} · PID {ProcessId}";

    private static string FormatEndpoint(string address, int port)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return "N/A";
        }

        return address.Contains(':') ? $"[{address}]:{port}" : $"{address}:{port}";
    }
}
