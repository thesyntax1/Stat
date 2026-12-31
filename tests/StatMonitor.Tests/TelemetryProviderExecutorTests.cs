using StatMonitor.Services;
using StatMonitor.Telemetry;

namespace StatMonitor.Tests;

[TestClass]
public sealed class TelemetryProviderExecutorTests
{
    [TestMethod]
    public async Task ImmediateFailureIsRetried()
    {
        var provider = new FakeProvider(call =>
        {
            if (call == 1)
            {
                throw new InvalidOperationException("transient");
            }

            return "measured";
        });
        var tracker = new ProviderHealthTracker();
        var executor = CreateExecutor(tracker, retryCount: 1);
        var warnings = new List<string>();

        var value = await executor.ExecuteAsync(provider, warnings);

        Assert.AreEqual("measured", value);
        Assert.AreEqual(2, provider.Calls);
        Assert.AreEqual(0, warnings.Count);
        Assert.IsTrue(tracker.Snapshot().Single().IsHealthy);
    }

    [TestMethod]
    public async Task FailureReturnsFallbackWithoutAffectingAnotherProvider()
    {
        var tracker = new ProviderHealthTracker();
        var executor = CreateExecutor(tracker, retryCount: 0);
        var failing = new FakeProvider(_ => throw new InvalidOperationException("WMI offline"), "Failing");
        var healthy = new FakeProvider(_ => "ok", "Healthy");
        var warnings = new List<string>();

        var fallback = await executor.ExecuteAsync(failing, warnings);
        var measured = await executor.ExecuteAsync(healthy, warnings);

        Assert.AreEqual("fallback", fallback);
        Assert.AreEqual("ok", measured);
        Assert.AreEqual(1, warnings.Count);
        var states = tracker.Snapshot();
        Assert.IsFalse(states.Single(item => item.Name == "Failing").IsHealthy);
        Assert.IsTrue(states.Single(item => item.Name == "Healthy").IsHealthy);
    }

    [TestMethod]
    public async Task TimeoutReturnsFallbackAndRecordsProviderFailure()
    {
        var tracker = new ProviderHealthTracker();
        var executor = CreateExecutor(tracker, retryCount: 0);
        var slow = new FakeProvider(_ =>
        {
            System.Threading.Thread.Sleep(1500);
            return "late";
        });
        var warnings = new List<string>();

        var value = await executor.ExecuteAsync(slow, warnings);

        Assert.AreEqual("fallback", value);
        Assert.IsTrue(warnings.Single().Contains("zaman aşımı", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(tracker.Snapshot().Single().IsHealthy);
    }

    private static TelemetryProviderExecutor CreateExecutor(
        ProviderHealthTracker tracker,
        int retryCount)
    {
        return new TelemetryProviderExecutor(
            tracker,
            new TelemetryProviderOptions
            {
                Timeout = TimeSpan.FromSeconds(1),
                RetryCount = retryCount,
                RetryDelay = TimeSpan.Zero
            });
    }

    private sealed class FakeProvider : ITelemetryProvider<string>
    {
        private readonly Func<int, string> _read;
        private readonly string _name;

        public FakeProvider(Func<int, string> read, string name = "Fake")
        {
            _read = read;
            _name = name;
        }

        public string Name => _name;
        public int Calls { get; private set; }

        public string Read(CancellationToken cancellationToken, ICollection<string> warnings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return _read(Calls);
        }

        public string CreateFallback()
        {
            return "fallback";
        }
    }
}
