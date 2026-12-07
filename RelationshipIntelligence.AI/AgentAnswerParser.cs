using ServiceContracts.DTOs.AgentDTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Parses the model's answer into the structured contract. The JSON
    /// envelope is optional: plain text is always a valid answer. Claims may
    /// only reference people the turn's tools actually returned; anything else
    /// is dropped and disclosed as a limitation instead of being shown.
    /// </summary>
    public static class AgentAnswerParser
    {
        public const int MaxTextLength = 8000;

        public const int MaxClaims = 12;

        public const int MaxFollowUpLength = 500;

        public static AgentAnswer Parse(string? content, ISet<Guid> groundedPersonIds, out List<string> issues)
        {
            issues = new List<string>();
            var raw = (content ?? string.Empty).Trim();
            var answer = new AgentAnswer { Text = raw };

            var json = TryUnwrapJson(raw);
            if (json != null)
            {
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("answer", out var textElement)
                        && textElement.ValueKind == JsonValueKind.String)
                    {
                        answer.Text = textElement.GetString() ?? string.Empty;
                        ParseClaims(doc.RootElement, groundedPersonIds ?? new HashSet<Guid>(), answer, issues);
                        if (doc.RootElement.TryGetProperty("followUp", out var followUp)
                            && followUp.ValueKind == JsonValueKind.String)
                            answer.FollowUp = Truncate(followUp.GetString()!.Trim(), MaxFollowUpLength, "follow-up", issues);
                    }
                }
                catch (JsonException)
                {
                    // Looks like JSON but is not the contract: keep it as text.
                }
            }

            answer.Text = Truncate(answer.Text.Trim(), MaxTextLength, "text", issues);
            if (answer.Text.Length == 0)
                issues.Add("empty-answer");
            return answer;
        }

        private static string? TryUnwrapJson(string raw)
        {
            if (raw.StartsWith("```", StringComparison.Ordinal))
            {
                var firstNewline = raw.IndexOf('\n');
                var lastFence = raw.LastIndexOf("```", StringComparison.Ordinal);
                if (firstNewline >= 0 && lastFence > firstNewline)
                    return raw[(firstNewline + 1)..lastFence].Trim();
            }
            return raw.StartsWith('{') ? raw : null;
        }

        private static void ParseClaims(
            JsonElement root,
            ISet<Guid> grounded,
            AgentAnswer answer,
            List<string> issues)
        {
            if (!root.TryGetProperty("claims", out var claims) || claims.ValueKind != JsonValueKind.Array)
                return;

            var all = claims.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object).ToList();
            if (all.Count > MaxClaims)
                issues.Add($"claims truncated to {MaxClaims} of {all.Count}");

            var dropped = 0;
            foreach (var claim in all.Take(MaxClaims))
            {
                var text = claim.TryGetProperty("text", out var textElement)
                    && textElement.ValueKind == JsonValueKind.String
                        ? (textElement.GetString() ?? string.Empty).Trim()
                        : string.Empty;
                if (text.Length == 0)
                    continue;

                var ids = new List<Guid>();
                var hadIds = false;
                if (claim.TryGetProperty("personIds", out var idArray) && idArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var idElement in idArray.EnumerateArray())
                    {
                        hadIds = true;
                        if (idElement.ValueKind == JsonValueKind.String
                            && Guid.TryParse(idElement.GetString(), out var id)
                            && grounded.Contains(id)
                            && !ids.Contains(id))
                            ids.Add(id);
                    }
                }

                if (hadIds && ids.Count == 0)
                {
                    // Every reference was fabricated: hide the claim entirely.
                    dropped++;
                    continue;
                }
                if (hadIds && ids.Count < idArrayLength(claim))
                    dropped++;

                answer.Claims.Add(new AgentClaim { Text = text, PersonIds = ids });
            }

            if (dropped > 0)
            {
                issues.Add($"ungrounded-claims: {dropped} claim(s) referenced people no tool returned");
                answer.Limitations.Add(
                    $"{dropped} claim(s) were hidden because they referenced people no tool returned.");
            }

            static int idArrayLength(JsonElement claim) =>
                claim.TryGetProperty("personIds", out var ids) && ids.ValueKind == JsonValueKind.Array
                    ? ids.GetArrayLength()
                    : 0;
        }

        private static string Truncate(string value, int max, string label, List<string> issues)
        {
            if (value.Length <= max)
                return value;
            issues.Add($"{label} truncated to {max} characters");
            return value[..max];
        }
    }
}
