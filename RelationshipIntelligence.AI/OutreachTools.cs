using Microsoft.SemanticKernel;
using ServiceContracts;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Outreach batch and draft listing tools. Read-only.
    /// </summary>
    public sealed class OutreachTools
    {
        private readonly IOutreachService? _outreach;

        public OutreachTools(IOutreachService? outreach = null)
        {
            _outreach = outreach;
        }

        [KernelFunction, Description("List outreach batches (who was suggested for contact, which channel, draft status). Powers 'what outreach did I plan / what drafts exist' questions. Read-only.")]
        public async Task<string> ListOutreachBatchesAsync()
        {
            if (_outreach == null)
                return JsonSerializer.Serialize(new { error = "Outreach lookup is unavailable." }, ToolJson.Options);
            var batches = await _outreach.ListAsync();
            return JsonSerializer.Serialize(batches
                .OrderByDescending(b => b.CreatedAtUtc)
                .Take(20)
                .Select(b => new
                {
                    b.OutreachBatchId,
                    b.Intent,
                    b.Channel,
                    b.Status,
                    b.CreatedAtUtc,
                    members = b.Members.Select(m => new { m.PersonId, m.PersonName, m.Reason, m.Excluded }),
                    drafts = b.Drafts.Select(d => new { d.CommunicationDraftId, d.PersonId, d.PersonName, d.Channel, d.Status })
                }), ToolJson.Options);
        }
    }
}
