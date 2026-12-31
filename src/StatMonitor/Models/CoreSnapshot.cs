namespace StatMonitor.Models;

public sealed record CoreSnapshot(
    int Index,
    double LoadPercent)
{
    public string Name => $"Çekirdek {Index}";
    public string LoadCategory => LoadPercent >= 90 ? "Critical" : LoadPercent >= 70 ? "High" : "Normal";
}
