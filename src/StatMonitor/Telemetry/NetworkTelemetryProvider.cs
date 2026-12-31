using System.Management;
using StatMonitor.Models;

namespace StatMonitor.Telemetry;

public sealed class NetworkTelemetryProvider : ITelemetryProvider<IReadOnlyList<NetworkSnapshot>>
{
    public string Name => "Network";

    public IReadOnlyList<NetworkSnapshot> CreateFallback()
    {
        return Array.Empty<NetworkSnapshot>();
    }

    public IReadOnlyList<NetworkSnapshot> Read(CancellationToken cancellationToken, ICollection<string> warnings)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var networks = new List<NetworkSnapshot>();

        using var searcher = new ManagementObjectSearcher(
            "SELECT Name, BytesReceivedPersec, BytesSentPersec, PacketsReceivedPersec, PacketsSentPersec, CurrentBandwidth FROM Win32_PerfFormattedData_Tcpip_NetworkInterface");
        using var results = searcher.Get();

        foreach (ManagementObject item in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (item)
            {
                var name = WmiValue.StringValue(item, "Name");
                if (string.IsNullOrWhiteSpace(name) || IsExcludedNetworkAdapter(name))
                {
                    continue;
                }

                var received = Math.Max(0, WmiValue.DoubleValue(item, "BytesReceivedPersec"));
                var sent = Math.Max(0, WmiValue.DoubleValue(item, "BytesSentPersec"));
                var linkSpeedMbps = Math.Max(0, WmiValue.DoubleValue(item, "CurrentBandwidth")) / 1_000_000.0;

                if (linkSpeedMbps <= 0 && received <= 0 && sent <= 0)
                {
                    continue;
                }

                networks.Add(new NetworkSnapshot(
                    name,
                    received,
                    sent,
                    Math.Max(0, WmiValue.DoubleValue(item, "PacketsReceivedPersec")),
                    Math.Max(0, WmiValue.DoubleValue(item, "PacketsSentPersec")),
                    linkSpeedMbps));
            }
        }

        return networks.OrderBy(network => network.Name).ToList();
    }

    private static bool IsExcludedNetworkAdapter(string name)
    {
        return name.Contains("loopback", StringComparison.OrdinalIgnoreCase)
            || name.Contains("isatap", StringComparison.OrdinalIgnoreCase)
            || name.Contains("teredo", StringComparison.OrdinalIgnoreCase);
    }
}
