using Microsoft.SemanticKernel;
using ServiceContracts;
using System.ComponentModel;
using System.Linq;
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
                return ToolJson.Serialize(new ToolResults.Failure("Outreach lookup is unavailable."));
            var batches = await _outreach.ListAsync();
            return ToolJson.Serialize(batches
                .OrderByDescending(b => b.CreatedAtUtc)
                .Take(20)
                .Select(b => new ToolResults.Outreach.Batch(
                    b.OutreachBatchId,
                    b.Intent,
                    b.Channel,
                    b.Status,
                    b.CreatedAtUtc,
                    b.Members.Select(m => new ToolResults.Outreach.Member(m.PersonId, m.PersonName, m.Reason, m.Excluded)),
                    b.Drafts.Select(d => new ToolResults.Outreach.Draft(d.CommunicationDraftId, d.PersonId, d.PersonName, d.Channel, d.Status)))));
        }
    }
}
