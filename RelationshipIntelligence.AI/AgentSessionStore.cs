using ServiceContracts;
using ServiceContracts.DTOs.AgentDTOs;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// In-memory working state for co-pilot sessions with a sliding idle
    /// lifetime. Expiry is driven by a min-heap of deadlines, so a request
    /// never scans every stored session. Keyed by owner + session: one user
    /// can never read another's state.
    /// </summary>
    public sealed class AgentSessionStore : IAgentSessionStore
    {
        private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

        private sealed class Entry
        {
            public AgentSession Session { get; set; } = null!;

            public DateTime Expires { get; set; }
        }

        private readonly object _gate = new();
        private readonly Dictionary<string, Entry> _sessions = new(StringComparer.Ordinal);
        private readonly PriorityQueue<string, DateTime> _expiries = new();
        private readonly Func<DateTime> _clock;

        public AgentSessionStore(Func<DateTime>? clock = null)
        {
            _clock = clock ?? (() => DateTime.UtcNow);
        }

        private static string Key(Guid ownerId, Guid sessionId) => $"{ownerId:N}:{sessionId:N}";

        public Task<AgentSession> GetOrCreateAsync(Guid? sessionId, Guid ownerId)
        {
            lock (_gate)
            {
                var now = _clock();
                Expire(now);

                if (sessionId != null)
                {
                    var key = Key(ownerId, sessionId.Value);
                    if (_sessions.TryGetValue(key, out var existing))
                    {
                        existing.Session.UpdatedAtUtc = now;
                        Touch(key, existing, now);
                        return Task.FromResult(existing.Session);
                    }
                }

                var session = new AgentSession
                {
                    SessionId = Guid.NewGuid(),
                    UpdatedAtUtc = now
                };
                var newKey = Key(ownerId, session.SessionId);
                var entry = new Entry { Session = session };
                _sessions[newKey] = entry;
                Touch(newKey, entry, now);
                return Task.FromResult(session);
            }
        }

        public Task SaveAsync(Guid ownerId, AgentSession session)
        {
            lock (_gate)
            {
                var now = _clock();
                Expire(now);
                session.UpdatedAtUtc = now;

                var key = Key(ownerId, session.SessionId);
                if (!_sessions.TryGetValue(key, out var entry))
                {
                    entry = new Entry();
                    _sessions[key] = entry;
                }
                entry.Session = session;
                Touch(key, entry, now);
                return Task.CompletedTask;
            }
        }

        private void Touch(string key, Entry entry, DateTime now)
        {
            entry.Expires = now.Add(Lifetime);
            _expiries.Enqueue(key, entry.Expires);
        }

        private void Expire(DateTime now)
        {
            while (_expiries.TryPeek(out var key, out var expiresAt) && expiresAt <= now)
            {
                _expiries.Dequeue();
                // A later queue item may have extended this session: only
                // remove it when its own deadline has actually passed.
                if (_sessions.TryGetValue(key, out var entry) && entry.Expires <= now)
                    _sessions.Remove(key);
            }
        }
    }
}
