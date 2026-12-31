namespace StatMonitor.Models;

public sealed record NetworkSnapshot(
    string Name,
    double ReceivedBytesPerSecond,
    double SentBytesPerSecond,
    double PacketsReceivedPerSecond,
    double PacketsSentPerSecond,
    double LinkSpeedMbps)
{
    public double TotalBytesPerSecond => ReceivedBytesPerSecond + SentBytesPerSecond;

    public string ReceiveText => FormatRate(ReceivedBytesPerSecond);
    public string SendText => FormatRate(SentBytesPerSecond);
    public string TotalText => FormatRate(TotalBytesPerSecond);

    public double UtilizationPercent => LinkSpeedMbps <= 0
        ? 0
        : Math.Clamp(TotalBytesPerSecond * 8.0 / (LinkSpeedMbps * 1_000_000.0) * 100.0, 0, 100);

    public string UtilizationText => LinkSpeedMbps > 0
        ? $"{UtilizationPercent:0.0} %"
        : "N/A";

    public string LinkSpeedText => LinkSpeedMbps > 0
        ? $"{LinkSpeedMbps:0} Mbps"
        : "N/A";

    private static string FormatRate(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0 || double.IsNaN(bytesPerSecond) || double.IsInfinity(bytesPerSecond))
        {
            return "0 B/s";
        }

        string[] units = { "B/s", "KB/s", "MB/s", "GB/s", "TB/s" };
        var order = Math.Clamp((int)Math.Floor(Math.Log(bytesPerSecond, 1024)), 0, units.Length - 1);
        return $"{bytesPerSecond / Math.Pow(1024, order):0.0} {units[order]}";
    }
}
