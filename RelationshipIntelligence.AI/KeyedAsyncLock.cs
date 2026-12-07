using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Serializes work per key (for example one co-pilot session) while
    /// different keys stay fully concurrent. Entries are removed when idle, so
    /// the map does not grow with the number of sessions ever seen.
    /// </summary>
    public sealed class KeyedAsyncLock
    {
        private sealed class Entry
        {
            public SemaphoreSlim Semaphore { get; } = new(1, 1);

            public int References { get; set; }
        }

        private readonly object _gate = new();
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

        public async Task<IDisposable> AcquireAsync(string key, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("A lock key is required.", nameof(key));

            Entry entry;
            lock (_gate)
            {
                if (!_entries.TryGetValue(key, out entry!))
                {
                    entry = new Entry();
                    _entries[key] = entry;
                }
                entry.References++;
            }

            try
            {
                await entry.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                ReleaseReference(key, entry);
                throw;
            }
            return new Releaser(this, key, entry);
        }

        private void ReleaseReference(string key, Entry entry)
        {
            lock (_gate)
            {
                entry.References--;
                if (entry.References > 0)
                    return;
                _entries.Remove(key);
                entry.Semaphore.Dispose();
            }
        }

        private sealed class Releaser : IDisposable
        {
            private readonly KeyedAsyncLock _owner;
            private readonly string _key;
            private readonly Entry _entry;
            private int _disposed;

            public Releaser(KeyedAsyncLock owner, string key, Entry entry)
            {
                _owner = owner;
                _key = key;
                _entry = entry;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;
                _entry.Semaphore.Release();
                _owner.ReleaseReference(_key, _entry);
            }
        }
    }
}
