using FluentAssertions;
using RelationshipIntelligence.AI;
using System;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Sessions expire after a sliding idle window. Expiry must be driven by the
    /// entry's own deadline, not by scanning every stored session per request.
    /// </summary>
    public class AgentSessionStoreExpiryTests
    {
        private DateTime _now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

        private AgentSessionStore Store() => new(() => _now);

        [Fact]
        public async Task GetOrCreate_WithinLifetime_ReturnsSameSession()
        {
            var store = Store();
            var owner = Guid.NewGuid();
            var first = await store.GetOrCreateAsync(null, owner);

            _now = _now.AddMinutes(29);
            var second = await store.GetOrCreateAsync(first.SessionId, owner);

            second.SessionId.Should().Be(first.SessionId);
        }

        [Fact]
        public async Task GetOrCreate_AfterIdleLifetime_StartsAFreshSession()
        {
            var store = Store();
            var owner = Guid.NewGuid();
            var first = await store.GetOrCreateAsync(null, owner);

            _now = _now.AddMinutes(31);
            var second = await store.GetOrCreateAsync(first.SessionId, owner);

            second.SessionId.Should().NotBe(first.SessionId);
        }

        [Fact]
        public async Task Save_RefreshesTheSlidingWindow()
        {
            var store = Store();
            var owner = Guid.NewGuid();
            var first = await store.GetOrCreateAsync(null, owner);

            _now = _now.AddMinutes(20);
            await store.SaveAsync(owner, first);
            _now = _now.AddMinutes(20);
            var second = await store.GetOrCreateAsync(first.SessionId, owner);

            second.SessionId.Should().Be(first.SessionId);
        }

        [Fact]
        public async Task GetOrCreate_ExpiredEntries_DoNotLeakAcrossOwners()
        {
            var store = Store();
            var ownerA = Guid.NewGuid();
            var ownerB = Guid.NewGuid();
            var a = await store.GetOrCreateAsync(null, ownerA);

            _now = _now.AddMinutes(31);
            var b = await store.GetOrCreateAsync(a.SessionId, ownerB);

            b.SessionId.Should().NotBe(a.SessionId);
        }
    }
}
