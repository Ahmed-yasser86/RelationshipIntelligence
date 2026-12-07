using FluentAssertions;
using RelationshipIntelligence.AI;
using System;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// A per-user daily token budget: spend is counted from provider usage,
    /// resets at UTC midnight, and one user's spend never affects another.
    /// </summary>
    public class AiUsageMeterTests
    {
        private DateTimeOffset _now = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

        private AiUsageMeter Meter(int limit = 100) => new(new AiUsageOptions
        {
            DailyTokenLimit = limit,
            Clock = () => _now
        });

        [Fact]
        public void UsedToday_StartsAtZero()
        {
            Meter().UsedToday("user-a").Should().Be(0);
        }

        [Fact]
        public void Record_Accumulates()
        {
            var meter = Meter();
            meter.Record("user-a", 30);
            meter.Record("user-a", 12);

            meter.UsedToday("user-a").Should().Be(42);
        }

        [Fact]
        public void IsExhausted_AtTheLimit()
        {
            var meter = Meter(limit: 50);
            meter.Record("user-a", 49);
            meter.IsExhausted("user-a").Should().BeFalse();

            meter.Record("user-a", 1);
            meter.IsExhausted("user-a").Should().BeTrue();
        }

        [Fact]
        public void Record_NextDay_Resets()
        {
            var meter = Meter(limit: 50);
            meter.Record("user-a", 50);
            _now = _now.AddDays(1);

            meter.UsedToday("user-a").Should().Be(0);
            meter.IsExhausted("user-a").Should().BeFalse();
        }

        [Fact]
        public void Keys_AreIsolated()
        {
            var meter = Meter(limit: 10);
            meter.Record("user-a", 10);

            meter.IsExhausted("user-a").Should().BeTrue();
            meter.IsExhausted("user-b").Should().BeFalse();
        }

        [Fact]
        public void Record_NonPositiveOrEmpty_IsIgnored()
        {
            var meter = Meter();
            meter.Record("user-a", 0);
            meter.Record("user-a", -5);
            meter.Record("", 10);

            meter.UsedToday("user-a").Should().Be(0);
        }
    }
}
