using FluentAssertions;
using RelationshipIntelligence.AI;
using System;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// A provider that keeps failing must stop costing a full retry budget per
    /// turn: open the circuit, reject fast, probe once, close on success.
    /// </summary>
    public class ProviderCircuitBreakerTests
    {
        private DateTimeOffset _now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

        private ProviderCircuitBreaker Breaker(int threshold = 3, int openSeconds = 30) =>
            new(new CircuitBreakerOptions
            {
                FailureThreshold = threshold,
                OpenDuration = TimeSpan.FromSeconds(openSeconds),
                Clock = () => _now
            });

        [Fact]
        public void IsOpen_StartsClosed()
        {
            Breaker().IsOpen("user-a").Should().BeFalse();
        }

        [Fact]
        public void IsOpen_OpensAfterThresholdFailures()
        {
            var breaker = Breaker(threshold: 3);

            breaker.RecordFailure("user-a");
            breaker.RecordFailure("user-a");
            breaker.IsOpen("user-a").Should().BeFalse();

            breaker.RecordFailure("user-a");
            breaker.IsOpen("user-a").Should().BeTrue();
        }

        [Fact]
        public void IsOpen_KeysAreIsolated()
        {
            var breaker = Breaker(threshold: 1);

            breaker.RecordFailure("user-a");

            breaker.IsOpen("user-a").Should().BeTrue();
            breaker.IsOpen("user-b").Should().BeFalse();
        }

        [Fact]
        public void IsOpen_AfterOpenDuration_AllowsOneProbe()
        {
            var breaker = Breaker(threshold: 1, openSeconds: 30);
            breaker.RecordFailure("user-a");

            _now = _now.AddSeconds(31);

            breaker.IsOpen("user-a").Should().BeFalse();
            // the probe is in flight: a second concurrent request is rejected
            breaker.IsOpen("user-a").Should().BeTrue();
        }

        [Fact]
        public void RecordSuccess_AfterProbe_ClosesTheCircuit()
        {
            var breaker = Breaker(threshold: 1, openSeconds: 30);
            breaker.RecordFailure("user-a");
            _now = _now.AddSeconds(31);
            breaker.IsOpen("user-a").Should().BeFalse();

            breaker.RecordSuccess("user-a");

            breaker.IsOpen("user-a").Should().BeFalse();
        }

        [Fact]
        public void RecordFailure_AfterFailedProbe_Reopens()
        {
            var breaker = Breaker(threshold: 1, openSeconds: 30);
            breaker.RecordFailure("user-a");
            _now = _now.AddSeconds(31);
            breaker.IsOpen("user-a").Should().BeFalse();

            breaker.RecordFailure("user-a");

            breaker.IsOpen("user-a").Should().BeTrue();
        }

        [Fact]
        public void RecordSuccess_ResetsTheFailureCount()
        {
            var breaker = Breaker(threshold: 3);
            breaker.RecordFailure("user-a");
            breaker.RecordFailure("user-a");
            breaker.RecordSuccess("user-a");

            breaker.RecordFailure("user-a");
            breaker.RecordFailure("user-a");

            breaker.IsOpen("user-a").Should().BeFalse();
        }
    }
}
