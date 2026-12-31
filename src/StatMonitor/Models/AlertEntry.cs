namespace StatMonitor.Models;

public sealed record AlertEntry(
    DateTime Timestamp,
    string Severity,
    string Message);
