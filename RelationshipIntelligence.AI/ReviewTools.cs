using Microsoft.SemanticKernel;
using ServiceContracts;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Unapproved AI proposals awaiting review. Nothing here is durable
    /// truth. Read-only.
    /// </summary>
    public sealed class ReviewTools
    {
        private readonly IPersonGetterService _persons;
        private readonly IRelationshipMemoryService _memory;
        private readonly IMeetingService _meetings;

        public ReviewTools(
            IPersonGetterService persons,
            IRelationshipMemoryService memory,
            IMeetingService meetings)
        {
            _persons = persons;
            _memory = memory;
            _meetings = meetings;
        }

        [KernelFunction, Description("Get unapproved AI proposals awaiting review: suggested memory entries and suggested meeting findings. Nothing here is durable truth. Read-only.")]
        public async Task<string> GetPendingReviewAsync()
        {
            var suggestions = new List<ToolResults.Review.Suggestion>();
            var people = await _persons.GetAllPersons();
            foreach (var person in people.Where(p => p != null).Take(200))
            {
                List<ServiceContracts.DTOs.MemoryDTOs.MemoryEntryResponse> entries;
                try
                {
                    entries = await _memory.ListForPersonAsync(person!.PersonId);
                }
                catch (KeyNotFoundException)
                {
                    continue;
                }
                foreach (var entry in entries
                    .Where(e => e.Status == 0 && e.Provenance == Entities.MemoryProvenance.AiSuggested)
                    .Take(5))
                    suggestions.Add(new ToolResults.Review.Suggestion(
                        "memory",
                        person!.Name,
                        person.PersonId,
                        entry.Kind.ToString(),
                        entry.Title));
                if (suggestions.Count >= 30) break;
            }
            var meetings = await _meetings.ListAsync();
            foreach (var meeting in meetings.Take(50))
            {
                foreach (var finding in meeting.Findings
                    .Where(f => f.Status == Entities.FindingStatus.Suggested)
                    .Take(5))
                    suggestions.Add(new ToolResults.Review.Suggestion(
                        "meeting",
                        finding.MappedPersonName,
                        finding.MappedPersonId,
                        finding.Kind.ToString(),
                        finding.Title));
                if (suggestions.Count >= 50) break;
            }
            return ToolJson.Serialize(suggestions);
        }
    }
}
