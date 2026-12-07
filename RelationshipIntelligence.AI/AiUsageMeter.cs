using System;
using System.Collections.Generic;

namespace RelationshipIntelligence.AI
{
    public sealed class AiUsageOptions
    {
        public int DailyTokenLimit { get; init; } = 200_000;

        /// <summary>Injectable clock so the daily reset is tested deterministically.</summary>
        public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// In-memory per-user daily token meter. The provider reports the actual
    /// usage; this only counts it and answers "is this user out of budget".
    /// The interface is deliberately small so a persistent/distributed store
    /// can replace the dictionary later without touching callers.
    /// </summary>
    public sealed class AiUsageMeter
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, (DateOnly Day, long Tokens)> _usage = new(StringComparer.Ordinal);
        private readonly AiUsageOptions _options;

        public AiUsageMeter(AiUsageOptions? options = null)
        {
            _options = options ?? new AiUsageOptions();
        }

        public int UsedToday(string userKey)
        {
            if (string.IsNullOrWhiteSpace(userKey))
                return 0;
            lock (_gate)
            {
                return _usage.TryGetValue(userKey, out var entry) && entry.Day == Today()
                    ? (int)Math.Min(int.MaxValue, entry.Tokens)
                    : 0;
            }
        }

        public bool IsExhausted(string userKey) => UsedToday(userKey) >= _options.DailyTokenLimit;

        public void Record(string userKey, int tokens)
        {
            if (string.IsNullOrWhiteSpace(userKey) || tokens <= 0)
                return;
            lock (_gate)
            {
                var today = Today();
                var current = _usage.TryGetValue(userKey, out var entry) && entry.Day == today
                    ? entry.Tokens
                    : 0;
                _usage[userKey] = (today, current + tokens);
            }
        }

        private DateOnly Today() => DateOnly.FromDateTime(_options.Clock().UtcDateTime);
    }
}
