using StatMonitor.Models;
using StatMonitor.Telemetry;

namespace StatMonitor.Tests;

[TestClass]
public sealed class ConnectionTelemetryProviderTests
{
    [TestMethod]
    public void ParsesTcpUdpListenersAndProcessIds()
    {
        var processes = new[]
        {
            new ProcessSnapshot("browser.exe", 42, 1.5, 1024, "Running")
        };
        const string output = """
            Active Connections
              TCP    127.0.0.1:5000       0.0.0.0:0              LISTENING       42
              TCP    192.168.1.2:1234     93.184.216.34:443      ESTABLISHED     42
              UDP    0.0.0.0:53           *:*                                    99
            """;

        var connections = ConnectionTelemetryProvider.ParseNetstat(output, processes);

        Assert.AreEqual(3, connections.Count);
        Assert.IsTrue(connections.Single(item => item.LocalPort == 5000).IsListener);
        Assert.IsTrue(connections.Single(item => item.LocalPort == 1234).IsEstablished);
        Assert.AreEqual("browser.exe", connections.Single(item => item.LocalPort == 1234).ProcessName);
        Assert.IsTrue(connections.Single(item => item.Protocol == "UDP").IsUnknownProcess);
    }
}
