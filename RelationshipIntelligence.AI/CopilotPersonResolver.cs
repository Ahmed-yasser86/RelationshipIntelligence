using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Maps a name the user wrote to real contacts through the same
    /// QueryContacts tool the agent uses. Never guesses: zero matches and
    /// several matches are reported as such.
    /// </summary>
    public sealed class CopilotPersonResolver
    {
        private readonly RelationshipQueryPlugin _query;

        public CopilotPersonResolver(RelationshipQueryPlugin query)
        {
            _query = query;
        }

        public async Task<List<(Guid Id, string Name, string? Org, string? Role)>> ResolveCandidatesAsync(string name)
        {
            var raw = await _query.QueryContactsAsync(name: name, top: 5);
            var result = new List<(Guid, string, string?, string?)>();
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (!doc.RootElement.TryGetProperty("members", out var members)
                    || members.ValueKind != JsonValueKind.Array)
                    return result;
                foreach (var el in members.EnumerateArray().Take(5))
                {
                    if (!el.TryGetProperty("personId", out var idProp) || !el.TryGetProperty("name", out var nameProp))
                        continue;
                    string? org = null;
                    string? role = null;
                    if (el.TryGetProperty("organizations", out var orgs) && orgs.ValueKind == JsonValueKind.Array)
                        org = orgs.EnumerateArray().Select(e => e.GetString()).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
                    if (el.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
                        role = roles.EnumerateArray().Select(e => e.GetString()).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
                    result.Add((idProp.GetGuid(), nameProp.GetString() ?? "?", org, role));
                }
            }
            catch (JsonException) { }
            return result;
        }

        public async Task<(Guid? Id, string Message)> ResolveOneAsync(string name)
        {
            var candidates = await ResolveCandidatesAsync(name);
            var exact = candidates
                .Where(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exact.Count == 1)
                return (exact[0].Id, string.Empty);
            if (candidates.Count == 1)
                return (candidates[0].Id, string.Empty);
            if (candidates.Count == 0)
                return (null, $"I couldn't find anyone called \"{name}\".");
            var labels = string.Join(", ", candidates.Select(c => c.Org == null ? c.Name : $"{c.Name} ({c.Org})"));
            return (null, $"\"{name}\" matches more than one person: {labels}. Which one did you mean?");
        }
    }
}
