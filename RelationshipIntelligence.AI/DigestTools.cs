using Microsoft.SemanticKernel;
using ServiceContracts;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Weekly digest tools. Read-only.
    /// </summary>
    public sealed class DigestTools
    {
        private readonly IDigestService _digest;

        public DigestTools(IDigestService digest)
        {
            _digest = digest;
        }

        [KernelFunction, Description("Get the weekly digest: relationships to protect with suggestions and network health. Deterministic. Read-only.")]
        public async Task<string> GetDigestAsync()
        {
            var payload = await _digest.BuildAsync(string.Empty);
            return ToolJson.Serialize(new ToolResults.Digest.Payload(
                payload.WeekStartUtc,
                payload.NetworkHealth,
                payload.Entries.Select(e => new ToolResults.Digest.Entry(
                    e.Health.PersonId,
                    e.Health.Name,
                    e.Health.Band,
                    Math.Round(e.Health.UrgencyScore),
                    e.Suggestion))));
        }
    }
}
