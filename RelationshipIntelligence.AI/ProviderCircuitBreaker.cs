using System;
using System.Collections.Generic;

namespace RelationshipIntelligence.AI
{
    public sealed class CircuitBreakerOptions
    {
        public int FailureThreshold { get; init; } = 5;

        public TimeSpan OpenDuration { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>Injectable clock so the state machine is tested deterministically.</summary>
        public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Per-key circuit breaker for model providers. After a run of transient
    /// failures the circuit opens and requests fail fast; after the open window
    /// exactly one probe is allowed, and its outcome decides close or reopen.
    /// Thread-safe; keys are isolated from each other.
    /// </summary>
    public sealed class ProviderCircuitBreaker
    {
        private sealed class Entry
        {
            public int Failures;
            public DateTimeOffset? OpenedAt;
            public bool ProbeInFlight;
        }

        private readonly object _gate = new();
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
        private readonly CircuitBreakerOptions _options;

        public ProviderCircuitBreaker(CircuitBreakerOptions? options = null)
        {
            _options = options ?? new CircuitBreakerOptions();
        }

        public bool IsOpen(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return false;

            lock (_gate)
            {
                if (!_entries.TryGetValue(key, out var entry) || entry.OpenedAt == null)
                    return false;
                if (_options.Clock() < entry.OpenedAt.Value + _options.OpenDuration)
                    return true;
                // Half-open: allow exactly one probe.
                if (entry.ProbeInFlight)
                    return true;
                entry.ProbeInFlight = true;
                return false;
            }
        }

        public void RecordSuccess(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;
            lock (_gate)
            {
                _entries.Remove(key);
            }
        }

        public void RecordFailure(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return;
            lock (_gate)
            {
                if (!_entries.TryGetValue(key, out var entry))
                {
                    entry = new Entry();
                    _entries[key] = entry;
                }

                if (entry.OpenedAt != null)
                {
                    // The probe failed: start a fresh open window.
                    entry.OpenedAt = _options.Clock();
                    entry.ProbeInFlight = false;
                    return;
                }

                entry.Failures++;
                if (entry.Failures >= Math.Max(1, _options.FailureThreshold))
                {
                    entry.OpenedAt = _options.Clock();
                    entry.ProbeInFlight = false;
                }
            }
        }
    }
}
