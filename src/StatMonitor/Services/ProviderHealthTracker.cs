using StatMonitor.Models;

namespace StatMonitor.Services;

/// <summary>
/// Keeps provider health independent from the values returned by a snapshot.
/// A failed provider never changes another provider's health state.
/// </summary>
public sealed class ProviderHealthTracker
{
    private readonly object _sync = new();
    private readonly Dictionary<string, ProviderHealthState> _states = new(StringComparer.OrdinalIgnoreCase);

    public ProviderHealthSnapshot RecordSuccess(string name, TimeSpan duration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_sync)
        {
            var state = GetOrCreate(name);
            state.IsHealthy = true;
            state.LastSuccessfulTimestamp = DateTime.Now;
            state.LastError = null;
            state.ConsecutiveFailures = 0;
            state.LastDuration = duration;
            return state.ToSnapshot(name);
        }
    }

    public ProviderHealthSnapshot RecordFailure(string name, string error, TimeSpan duration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_sync)
        {
            var state = GetOrCreate(name);
            state.IsHealthy = false;
            state.LastError = error;
            state.ConsecutiveFailures++;
            state.LastDuration = duration;
            return state.ToSnapshot(name);
        }
    }

    public IReadOnlyList<ProviderHealthSnapshot> Snapshot()
    {
        lock (_sync)
        {
            return _states
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => pair.Value.ToSnapshot(pair.Key))
                .ToArray();
        }
    }

    private ProviderHealthState GetOrCreate(string name)
    {
        if (!_states.TryGetValue(name, out var state))
        {
            state = new ProviderHealthState();
            _states.Add(name, state);
        }

        return state;
    }

    private sealed class ProviderHealthState
    {
        public bool IsHealthy { get; set; }
        public DateTime? LastSuccessfulTimestamp { get; set; }
        public string? LastError { get; set; }
        public int ConsecutiveFailures { get; set; }
        public TimeSpan LastDuration { get; set; }

        public ProviderHealthSnapshot ToSnapshot(string name)
        {
            return new ProviderHealthSnapshot(
                name,
                IsHealthy,
                LastSuccessfulTimestamp,
                LastError,
                ConsecutiveFailures,
                LastDuration);
        }
    }
}
