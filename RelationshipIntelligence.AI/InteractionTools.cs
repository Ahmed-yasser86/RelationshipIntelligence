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
    /// Logged interaction tools. Read-only.
    /// </summary>
    public sealed class InteractionTools
    {
        private readonly IInteractionService _interactions;

        public InteractionTools(IInteractionService interactions)
        {
            _interactions = interactions;
        }

        [KernelFunction, Description("List logged interactions for one person, newest last. The observed evidence. Read-only.")]
        public async Task<string> GetInteractionHistoryAsync(
            [Description("The person's id (Guid).")] string personId,
            [Description("Maximum interactions to return.")] int limit = 20)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var rows = await _interactions.ListForPersonAsync(id.Value);
            return JsonSerializer.Serialize(rows.Take(Math.Clamp(limit, 1, 100)), ToolJson.Options);
        }

        [KernelFunction, Description("Show one person's contact history, newest first, optionally filtered by type (Call/Email/Meeting/Message) and since date (yyyy-MM-dd). Use AFTER identifying the person (QueryContacts first for 'who did I call' style questions). Read-only.")]
        public async Task<string> ListInteractionsAsync(
            [Description("The person's id (Guid).")] string personId,
            [Description("Interaction type Call/Email/Meeting/Message, or empty for all.")] string type = "",
            [Description("Only interactions on/after this date yyyy-MM-dd, or empty.")] string since = "",
            [Description("Maximum rows to return (1-100).")] int limit = 20)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var rows = await _interactions.ListForPersonAsync(id.Value);
            if (!string.IsNullOrWhiteSpace(type)
                && Enum.TryParse<ContactsManger.Core.Domain.Entities.EEnums.EnInteractionType>(type.Trim(), true, out var parsed))
                rows = rows.Where(r => r.InteractionType == parsed).ToList();
            if (!string.IsNullOrWhiteSpace(since)
                && DateTime.TryParse(since.Trim(), out var sinceDate))
            {
                var cutoff = sinceDate.ToUniversalTime();
                rows = rows.Where(r => r.TimeOfInteraction.ToUniversalTime() >= cutoff).ToList();
            }
            return JsonSerializer.Serialize(rows
                .OrderByDescending(r => r.TimeOfInteraction)
                .Take(Math.Clamp(limit, 1, 100)), ToolJson.Options);
        }
    }
}
