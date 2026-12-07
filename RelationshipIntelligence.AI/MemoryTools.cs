using Microsoft.SemanticKernel;
using ServiceContracts;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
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
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var entries = await _memory.ListForPersonAsync(id.Value);
            return ToolJson.Serialize(entries.Where(e => e.Status == 0));
        }

        [KernelFunction, Description("Get active goals and intents for one person. Read-only.")]
        public async Task<string> GetRelationshipGoalsAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var entries = await _memory.ListForPersonAsync(id.Value);
            return ToolJson.Serialize(entries.Where(e => e.Status == 0 && (e.Kind == Entities.RelationshipMemoryKind.Goal || e.Kind == Entities.RelationshipMemoryKind.Intent)));
        }

        [KernelFunction, Description("Get active commitments for one person, optionally across the network when no person is given. Read-only.")]
        public async Task<string> GetCommitmentsAsync(
            [Description("The person's id (Guid), or empty for the whole network.")] string personId = "")
        {
            if (ToolIds.Parse(personId) is Guid id)
            {
                var entries = await _memory.ListForPersonAsync(id);
                return ToolJson.Serialize(entries.Where(e => e.Status == 0 && e.Kind == Entities.RelationshipMemoryKind.Commitment));
            }

            var people = await _persons.GetAllPersons();
            var result = new List<ToolResults.Memory.Commitment>();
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
                foreach (var entry in entries.Where(e => e.Status == 0 && e.Kind == Entities.RelationshipMemoryKind.Commitment).Take(5))
                    result.Add(new ToolResults.Memory.Commitment(person!.Name, entry.Title, entry.Detail));
                if (result.Count >= 30) break;
            }
            return ToolJson.Serialize(result);
        }

        [KernelFunction, Description("List relationship memory entries (facts, goals, commitments, intent, preferences) for one person, optionally filtered by kind (Fact/Goal/Commitment/Intent/Preference/Topic/Milestone, empty for all). Powers 'what do I know / what did we agree' questions. Read-only.")]
        public async Task<string> ListMemoriesAsync(
            [Description("The person's id (Guid).")] string personId,
            [Description("Memory kind, or empty for all.")] string kind = "")
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var entries = await _memory.ListForPersonAsync(id.Value);
            if (!string.IsNullOrWhiteSpace(kind)
                && Enum.TryParse<Entities.RelationshipMemoryKind>(kind.Trim(), true, out var parsed))
                entries = entries.Where(e => e.Kind == parsed).ToList();
            return ToolJson.Serialize(entries
                .Where(e => e.Status == 0)
                .OrderByDescending(e => e.UpdatedAtUtc));
        }

        [KernelFunction, Description("Find unresolved follow-ups: open commitments for one person, or across the network when no person is given. Read-only.")]
        public async Task<string> FindPendingFollowUpsAsync(
            [Description("The person's id (Guid), or empty for the whole network.")] string personId = "")
        {
            Guid? filter = null;
            if (!string.IsNullOrWhiteSpace(personId))
            {
                filter = ToolIds.Parse(personId);
                if (filter == null)
                    return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            }

            var people = await _persons.GetAllPersons();
            var result = new List<ToolResults.Memory.FollowUp>();
            foreach (var person in people.Where(p => p != null && (filter == null || p!.PersonId == filter)).Take(200))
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
                foreach (var entry in entries.Where(e => e.Status == 0 && e.Kind == Entities.RelationshipMemoryKind.Commitment).Take(5))
                    result.Add(new ToolResults.Memory.FollowUp(person!.Name, person.PersonId, entry.Title, entry.Detail));
                if (result.Count >= 30) break;
            }
            return ToolJson.Serialize(result);
        }
    }
}
