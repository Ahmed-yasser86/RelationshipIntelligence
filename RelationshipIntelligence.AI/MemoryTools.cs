using Microsoft.SemanticKernel;
using ServiceContracts;
using System;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Relationship memory tools: facts, goals, commitments, intents and
    /// follow-ups. Read-only.
    /// </summary>
    public sealed class MemoryTools
    {
        private readonly IRelationshipMemoryService _memory;
        private readonly IPersonGetterService _persons;

        public MemoryTools(IRelationshipMemoryService memory, IPersonGetterService persons)
        {
            _memory = memory;
            _persons = persons;
        }

        [KernelFunction, Description("Get active relationship memory for one person: facts, goals, commitments, intent, with provenance. Read-only.")]
        public async Task<string> GetRelationshipContextAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var entries = await _memory.ListForPersonAsync(id.Value);
            return JsonSerializer.Serialize(entries.Where(e => e.Status == 0), ToolJson.Options);
        }

        [KernelFunction, Description("Get active goals and intents for one person. Read-only.")]
        public async Task<string> GetRelationshipGoalsAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var entries = await _memory.ListForPersonAsync(id.Value);
            return JsonSerializer.Serialize(entries.Where(e => e.Status == 0 && (e.Kind == Entities.RelationshipMemoryKind.Goal || e.Kind == Entities.RelationshipMemoryKind.Intent)), ToolJson.Options);
        }

        [KernelFunction, Description("Get active commitments for one person, optionally across the network when no person is given. Read-only.")]
        public async Task<string> GetCommitmentsAsync(
            [Description("The person's id (Guid), or empty for the whole network.")] string personId = "")
        {
            if (ToolIds.Parse(personId) is Guid id)
            {
                var entries = await _memory.ListForPersonAsync(id);
                return JsonSerializer.Serialize(entries.Where(e => e.Status == 0 && e.Kind == Entities.RelationshipMemoryKind.Commitment), ToolJson.Options);
            }

            var people = await _persons.GetAllPersons();
            var result = new System.Collections.Generic.List<object>();
            foreach (var person in people.Where(p => p != null).Take(200))
            {
                System.Collections.Generic.List<ServiceContracts.DTOs.MemoryDTOs.MemoryEntryResponse> entries;
                try
                {
                    entries = await _memory.ListForPersonAsync(person!.PersonId);
                }
                catch (KeyNotFoundException)
                {
                    continue;
                }
                foreach (var entry in entries.Where(e => e.Status == 0 && e.Kind == Entities.RelationshipMemoryKind.Commitment).Take(5))
                    result.Add(new { person = person!.Name, entry.Title, entry.Detail });
                if (result.Count >= 30) break;
            }
            return JsonSerializer.Serialize(result, ToolJson.Options);
        }

        [KernelFunction, Description("List relationship memory entries (facts, goals, commitments, intent, preferences) for one person, optionally filtered by kind (Fact/Goal/Commitment/Intent/Preference/Topic/Milestone, empty for all). Powers 'what do I know / what did we agree' questions. Read-only.")]
        public async Task<string> ListMemoriesAsync(
            [Description("The person's id (Guid).")] string personId,
            [Description("Memory kind, or empty for all.")] string kind = "")
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var entries = await _memory.ListForPersonAsync(id.Value);
            if (!string.IsNullOrWhiteSpace(kind)
                && Enum.TryParse<Entities.RelationshipMemoryKind>(kind.Trim(), true, out var parsed))
                entries = entries.Where(e => e.Kind == parsed).ToList();
            return JsonSerializer.Serialize(entries
                .Where(e => e.Status == 0)
                .OrderByDescending(e => e.UpdatedAtUtc), ToolJson.Options);
        }

        [KernelFunction, Description("Find unresolved follow-ups: open commitments across the network. Read-only.")]
        public async Task<string> FindPendingFollowUpsAsync()
        {
            var people = await _persons.GetAllPersons();
            var result = new System.Collections.Generic.List<object>();
            foreach (var person in people.Where(p => p != null).Take(200))
            {
                System.Collections.Generic.List<ServiceContracts.DTOs.MemoryDTOs.MemoryEntryResponse> entries;
                try
                {
                    entries = await _memory.ListForPersonAsync(person!.PersonId);
                }
                catch (KeyNotFoundException)
                {
                    continue;
                }
                foreach (var entry in entries.Where(e => e.Status == 0 && e.Kind == Entities.RelationshipMemoryKind.Commitment).Take(5))
                    result.Add(new { person = person!.Name, personId = person.PersonId, entry.Title, entry.Detail });
                if (result.Count >= 30) break;
            }
            return JsonSerializer.Serialize(result, ToolJson.Options);
        }
    }
}
