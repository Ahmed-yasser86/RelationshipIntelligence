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
            return JsonSerializer.Serialize(new
            {
                weekStartUtc = payload.WeekStartUtc,
                networkHealth = payload.NetworkHealth,
                entries = payload.Entries.Select(e => new
                {
                    personId = e.Health.PersonId,
                    personName = e.Health.Name,
                    band = e.Health.Band,
                    urgency = Math.Round(e.Health.UrgencyScore),
                    e.Suggestion
                })
            }, ToolJson.Options);
        }
    }
}
