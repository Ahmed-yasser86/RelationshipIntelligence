using Microsoft.SemanticKernel;
using Servicess;
using ServiceContracts;
using System;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Relationship event tools (birthdays, milestones, occasions). Read-only.
    /// </summary>
    public sealed class EventTools
    {
        private readonly IEventService _events;
        private readonly IRelationshipScoringService _scoring;

        public EventTools(IEventService events, IRelationshipScoringService scoring)
        {
            _events = events;
            _scoring = scoring;
        }

        [KernelFunction, Description("Get upcoming event occurrences with person and silence context. Read-only.")]
        public async Task<string> GetUpcomingEventsAsync(
            [Description("Window in days (1-60).")] int days = 21)
        {
            var occurrences = await _events.GetUpcomingAsync(Math.Clamp(days, 1, 60));
            return JsonSerializer.Serialize(occurrences, ToolJson.Options);
        }

        [KernelFunction, Description("List relationship events (birthdays, milestones, occasions), optionally for one person only. Filter by upcoming window in days and minimum importance 1-3. Powers 'what birthdays / events are coming' questions. Read-only.")]
        public async Task<string> ListEventsAsync(
            [Description("The person's id (Guid), or empty for everyone.")] string personId = "",
            [Description("Upcoming window in days (1-60).")] int days = 30,
            [Description("Minimum importance 1-3, or 0 for any.")] int minImportance = 0)
        {
            if (ToolIds.Parse(personId) is Guid id)
            {
                var entries = await _events.ListForPersonAsync(id);
                return JsonSerializer.Serialize(entries
                    .Where(e => minImportance <= 0 || e.Importance >= Math.Clamp(minImportance, 1, 3))
                    .OrderBy(e => e.OccursOn), ToolJson.Options);
            }
            var occurrences = await _events.GetUpcomingAsync(Math.Clamp(days, 1, 60));
            return JsonSerializer.Serialize(occurrences
                .Where(o => minImportance <= 0 || o.Importance >= Math.Clamp(minImportance, 1, 3))
                .OrderBy(o => o.InDays), ToolJson.Options);
        }

        [KernelFunction, Description("Find important upcoming events combined with relationship silence. Read-only.")]
        public async Task<string> FindUpcomingImportantEventsAsync(
            [Description("Window in days (1-60).")] int days = 14)
        {
            var occurrences = await _events.GetUpcomingAsync(Math.Clamp(days, 1, 60));
            var queue = await _scoring.GetQueueAsync(200);
            var states = queue.ToDictionary(q => q.PersonId);
            return JsonSerializer.Serialize(occurrences
                .OrderByDescending(o => o.Importance)
                .ThenBy(o => o.InDays)
                .Take(20)
                .Select(o => new
                {
                    o.PersonName,
                    o.Title,
                    o.InDays,
                    o.Importance,
                    silence = states.TryGetValue(o.PersonId, out var s) && s.LastContactAtUtc != null
                        ? $"quiet for {(s.SilenceDays ?? TieDecayModel.SilenceDays(s.LastContactAtUtc, DateTime.UtcNow))}d" : "no contact recorded"
                }), ToolJson.Options);
        }
    }
}
