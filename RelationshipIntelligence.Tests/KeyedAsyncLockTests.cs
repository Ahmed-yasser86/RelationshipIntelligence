using FluentAssertions;
using RelationshipIntelligence.AI;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Two messages for the same co-pilot session must not interleave their
    /// load → handle → save cycle. Different sessions must stay concurrent.
    /// </summary>
    public class KeyedAsyncLockTests
    {
        [Fact]
        public async Task Acquire_SameKey_Serializes()
        {
            var keyed = new KeyedAsyncLock();
            var first = await keyed.AcquireAsync("session-a");
            var secondTask = keyed.AcquireAsync("session-a");

            secondTask.IsCompleted.Should().BeFalse();

            first.Dispose();
            using var second = await secondTask;
            second.Should().NotBeNull();
        }

        [Fact]
        public async Task Acquire_DifferentKeys_DoNotBlock()
        {
            var keyed = new KeyedAsyncLock();
            using var first = await keyed.AcquireAsync("session-a");

            var secondTask = keyed.AcquireAsync("session-b");

            secondTask.IsCompletedSuccessfully.Should().BeTrue();
            (await secondTask).Dispose();
        }

        [Fact]
        public async Task Acquire_WaiterCancelled_DoesNotHoldTheLock()
        {
            var keyed = new KeyedAsyncLock();
            var first = await keyed.AcquireAsync("session-a");
            using var cts = new CancellationTokenSource();
            var waiter = keyed.AcquireAsync("session-a", cts.Token);

            cts.Cancel();
            await FluentActions.Awaiting(() => waiter).Should().ThrowAsync<OperationCanceledException>();

            first.Dispose();
            using var third = await keyed.AcquireAsync("session-a");
            third.Should().NotBeNull();
        }

        [Fact]
        public async Task Dispose_Twice_ReleasesOnce()
        {
            var keyed = new KeyedAsyncLock();
            var handle = await keyed.AcquireAsync("session-a");

            handle.Dispose();
            handle.Dispose();

            using var next = await keyed.AcquireAsync("session-a");
            next.Should().NotBeNull();
        }

        [Fact]
        public async Task Acquire_AfterRelease_WorksAgain()
        {
            var keyed = new KeyedAsyncLock();
            (await keyed.AcquireAsync("session-a")).Dispose();

            using var again = await keyed.AcquireAsync("session-a");

            again.Should().NotBeNull();
        }

        [Fact]
        public async Task Acquire_EmptyKey_Throws()
        {
            var keyed = new KeyedAsyncLock();

            await FluentActions.Awaiting(() => keyed.AcquireAsync(" "))
                .Should().ThrowAsync<ArgumentException>();
        }
    }
}
