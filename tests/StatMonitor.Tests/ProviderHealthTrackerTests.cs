using StatMonitor.Services;

namespace StatMonitor.Tests;

[TestClass]
public sealed class ProviderHealthTrackerTests
{
    [TestMethod]
    public void FailureIsIsolatedAndRecoveryResetsFailures()
    {
        var tracker = new ProviderHealthTracker();
        tracker.RecordSuccess("CPU", TimeSpan.FromMilliseconds(20));
        tracker.RecordFailure("Memory", "WMI unavailable", TimeSpan.FromMilliseconds(30));

        var snapshot = tracker.Snapshot();
        var cpu = snapshot.Single(item => item.Name == "CPU");
        var memory = snapshot.Single(item => item.Name == "Memory");

        Assert.IsTrue(cpu.IsHealthy);
        Assert.IsFalse(memory.IsHealthy);
        Assert.AreEqual("WMI unavailable", memory.LastError);
        Assert.AreEqual(1, memory.ConsecutiveFailures);
        Assert.IsNull(memory.LastSuccessfulTimestamp);

        tracker.RecordSuccess("Memory", TimeSpan.FromMilliseconds(25));
        memory = tracker.Snapshot().Single(item => item.Name == "Memory");
        Assert.IsTrue(memory.IsHealthy);
        Assert.IsNull(memory.LastError);
        Assert.AreEqual(0, memory.ConsecutiveFailures);
        Assert.IsNotNull(memory.LastSuccessfulTimestamp);
    }

    [TestMethod]
    public void OptionsAreNormalized()
    {
        var options = new StatMonitor.Telemetry.TelemetryProviderOptions
        {
            Timeout = TimeSpan.FromMilliseconds(10),
            RetryCount = 99,
            RetryDelay = TimeSpan.FromSeconds(20)
        }.Normalized();

        Assert.AreEqual(TimeSpan.FromSeconds(1), options.Timeout);
        Assert.AreEqual(3, options.RetryCount);
        Assert.AreEqual(TimeSpan.FromSeconds(5), options.RetryDelay);
    }
}
