namespace StatMonitor.Models;

public sealed record SensorReading(
    string Name,
    double Value,
    string Unit,
    string Category,
    bool IsAvailable = true)
{
    public string ValueText => IsAvailable && !double.IsNaN(Value) && !double.IsInfinity(Value)
        ? $"{Value:0.0} {Unit}"
        : "N/A";
}
