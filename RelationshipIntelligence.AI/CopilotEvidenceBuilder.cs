using ServiceContracts.DTOs.AgentDTOs;
using ServiceContracts.DTOs.CopilotDTOs;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// What one answer can honestly point to: evidence extracted from the
    /// tools that ran for that answer, plus person citations for the UI.
    /// </summary>
    public sealed class CopilotEvidenceBundle
    {
        public IReadOnlyList<AgentEvidence> Evidence { get; init; } = Array.Empty<AgentEvidence>();

        public IReadOnlyList<CopilotCitation> Citations { get; init; } = Array.Empty<CopilotCitation>();
    }

    /// <summary>
    /// Turns recorded tool results into the evidence shown behind an answer.
    /// Pure and deterministic: no model, no database, no global state.
    ///
    /// Rules that keep the "Why?" panel honest:
    /// - only what a tool actually returned becomes evidence;
    /// - a tool result contributes nothing when it cannot be understood;
    /// - the same person/organization is shown once, keeping the richest detail;
    /// - items the answer text mentions are listed first, so the evidence
    ///   follows the answer instead of a fixed snapshot.
    /// </summary>
    public static class CopilotEvidenceBuilder
    {
        public const int MaxEvidence = 6;

        public static CopilotEvidenceBundle Build(IReadOnlyList<CopilotToolCall> calls, string answerText)
        {
            var candidates = (calls ?? Array.Empty<CopilotToolCall>())
                .SelectMany(Extract)
                .ToList();

            var evidence = Deduplicate(candidates)
                .Select((item, index) => (item, index))
                .OrderByDescending(x => MentionScore(x.item.Title, answerText))
                .ThenBy(x => x.index)
                .Take(MaxEvidence)
                .Select(x => x.item)
                .ToList();

            var citations = evidence
                .Where(e => e.RefId != null && string.Equals(e.RefKind, "person", StringComparison.OrdinalIgnoreCase))
                .GroupBy(e => e.RefId)
                .Select(group => new CopilotCitation
                {
                    Kind = "person",
                    Id = group.Key,
                    Label = group.First().Title
                })
                .ToList();

            return new CopilotEvidenceBundle { Evidence = evidence, Citations = citations };
        }

        /// <summary>
        /// Every person id any tool of this turn returned, before the display
        /// cap. Used to decide whether a claim is grounded.
        /// </summary>
        public static ISet<Guid> GroundedPersonIds(IReadOnlyList<CopilotToolCall> calls) =>
            (calls ?? Array.Empty<CopilotToolCall>())
                .SelectMany(Extract)
                .Where(e => e.RefId != null && string.Equals(e.RefKind, "person", StringComparison.OrdinalIgnoreCase))
                .Select(e => e.RefId!.Value)
                .ToHashSet();

        private static IEnumerable<AgentEvidence> Extract(CopilotToolCall call)
        {
            if (string.IsNullOrWhiteSpace(call.Result))
                return Array.Empty<AgentEvidence>();

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(call.Result);
            }
            catch (JsonException)
            {
                // A tool that returned something unparseable is not evidence.
                return Array.Empty<AgentEvidence>();
            }

            using (document)
            {
                var root = document.RootElement;
                // Semantic Kernel reports function names without the "Async"
                // suffix, so match on the normalized name.
                var function = call.FunctionName.EndsWith("Async", StringComparison.Ordinal)
                    ? call.FunctionName[..^5]
                    : call.FunctionName;
                return function switch
                {
                    "ListOrganizations" => FromOrganizations(root),
                    "QueryContacts" or "SearchPeople" or "SearchRelationships"
                        or "ListOrganizationMembers" => FromPersonList(root, "members"),
                    "GetAttentionItems" or "FindRelationshipsOutsideCadence"
                        or "FindRecentRelationshipChanges" => FromPersonList(root, null),
                    "GetUpcomingEvents" or "ListEvents"
                        or "FindUpcomingImportantEvents" => FromEvents(root),
                    "ListMeetings" or "GetMeetingHistory" or "GetMeeting" => FromMeetings(root),
                    "ListInteractions" or "GetInteractionHistory" => FromInteractions(root),
                    "ListMemories" or "GetRelationshipContext" or "GetRelationshipGoals"
                        or "GetCommitments" or "FindPendingFollowUps" => FromMemories(root),
                    "GetPendingReview" => FromPendingReview(root),
                    "ListOutreachBatches" => FromOutreachBatches(root),
                    "GetDigest" => FromDigest(root),
                    "GetLargestClusters" => FromClusters(root),
                    "GetPerson" => FromPerson(root),
                    "GetRelationshipState" or "ExplainAttentionSignal"
                        or "GetRelationshipChanges" => FromPersonState(root),
                    _ => FromGeneric(root)
                };
            }
        }

        // ---- shape extractors -------------------------------------------------

        private static List<AgentEvidence> FromOrganizations(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            if (!TryProperty(root, "organizations", out var organizations)
                || organizations.ValueKind != JsonValueKind.Array)
                return items;

            foreach (var organization in organizations.EnumerateArray())
            {
                var name = Text(organization, "name");
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                var members = Number(organization, "memberCount");
                items.Add(new AgentEvidence
                {
                    Title = name!,
                    Detail = members == null
                        ? "Organization in your network."
                        : $"{members.Value.ToString("0", CultureInfo.InvariantCulture)} people in your network.",
                    Kind = "observed",
                    RefId = Id(organization, "circleId"),
                    RefKind = "organization"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromPersonList(JsonElement root, string? arrayName)
        {
            var items = new List<AgentEvidence>();
            var array = root;
            if (arrayName != null
                && (!TryProperty(root, arrayName, out array) || array.ValueKind != JsonValueKind.Array))
                return items;
            if (array.ValueKind != JsonValueKind.Array)
                return items;

            foreach (var element in array.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    continue;
                var evidence = PersonEvidence(element);
                if (evidence != null)
                    items.Add(evidence);
            }
            return items;
        }

        private static List<AgentEvidence> FromEvents(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                var eventTitle = Text(element, "title");
                var personName = Text(element, "personName");
                var title = personName ?? eventTitle;
                if (string.IsNullOrWhiteSpace(title))
                    continue;

                var details = new List<string>();
                if (personName != null && eventTitle != null)
                    details.Add(eventTitle);
                var inDays = Number(element, "inDays");
                if (inDays != null)
                    details.Add($"in {(int)inDays.Value}d");
                else if (Text(element, "occurrenceDate") is { } occurrence)
                    details.Add($"on {occurrence}");
                else if (Text(element, "occursOn") is { } occurs)
                    details.Add($"on {occurs}");
                var importance = Number(element, "importance");
                if (importance is > 0)
                    details.Add($"importance {(int)importance.Value}");

                items.Add(new AgentEvidence
                {
                    Title = title!,
                    Detail = details.Count == 0 ? "Upcoming event." : string.Join(", ", details) + ".",
                    Kind = "derived",
                    RefId = Id(element, "personId"),
                    RefKind = "person"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromMeetings(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                var title = Text(element, "title");
                if (string.IsNullOrWhiteSpace(title))
                    continue;
                var details = new List<string>();
                if (Text(element, "status") is { } status)
                    details.Add(status);
                var when = Text(element, "actualOccurredAtUtc") ?? Text(element, "occurredAtUtc");
                if (when != null && DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date))
                    details.Add(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                var people = Number(element, "people");
                if (people != null)
                    details.Add($"{(int)people.Value} people");

                items.Add(new AgentEvidence
                {
                    Title = title!,
                    Detail = details.Count == 0 ? "Meeting." : string.Join(" · ", details) + ".",
                    Kind = "observed",
                    RefId = Id(element, "meetingId"),
                    RefKind = "meeting"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromInteractions(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                var type = Text(element, "interactionType");
                var title = Text(element, "interactionTitle") ?? type;
                if (string.IsNullOrWhiteSpace(title))
                    continue;
                var details = new List<string>();
                if (type != null) details.Add(type);
                if (Text(element, "timeOfInteraction") is { } when
                    && DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date))
                    details.Add(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

                items.Add(new AgentEvidence
                {
                    Title = title!,
                    Detail = details.Count == 0 ? "Logged interaction." : string.Join(" · ", details) + ".",
                    Kind = "observed",
                    RefId = Id(element, "personId"),
                    RefKind = "person"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromMemories(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                var title = Text(element, "title");
                if (string.IsNullOrWhiteSpace(title))
                    continue;
                var details = new List<string>();
                // Commitments and follow-ups are read across people: name the
                // person so "Why?" never reads as if it were about someone else.
                if (Text(element, "personName") is { } personName)
                    details.Add(personName);
                if (Text(element, "kind") is { } kind)
                    details.Add(kind);
                if (Text(element, "detail") is { } detail)
                    details.Add(Truncate(detail, 140));

                items.Add(new AgentEvidence
                {
                    Title = title!,
                    Detail = details.Count == 0 ? "Saved memory." : string.Join(" · ", details) + ".",
                    Kind = "observed",
                    RefId = Id(element, "personId"),
                    RefKind = "person"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromClusters(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                if (!TryProperty(element, "members", out var members) || members.ValueKind != JsonValueKind.Array)
                    continue;
                var size = Number(element, "size");
                foreach (var member in members.EnumerateArray())
                {
                    if (member.ValueKind != JsonValueKind.String)
                        continue;
                    var name = member.GetString();
                    if (string.IsNullOrWhiteSpace(name))
                        continue;
                    items.Add(new AgentEvidence
                    {
                        Title = name!,
                        Detail = size == null
                            ? "Member of a shared-context cluster."
                            : $"Member of a shared-context cluster of {(int)size.Value} people.",
                        Kind = "derived"
                    });
                }
            }
            return items;
        }

        private static List<AgentEvidence> FromPendingReview(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                var person = Text(element, "person") ?? "Review item";
                var kind = Text(element, "kind");
                var title = Text(element, "title");
                items.Add(new AgentEvidence
                {
                    Title = kind == null ? person : $"{person} · {kind}",
                    Detail = title == null ? "Awaiting your review." : $"{title} (awaiting your review).",
                    Kind = "suggested",
                    RefId = Id(element, "personId"),
                    RefKind = "person"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromOutreachBatches(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                var intent = Text(element, "intent") ?? "Outreach batch";
                var details = new List<string>();
                if (Text(element, "channel") is { } channel) details.Add(channel);
                if (Text(element, "status") is { } status) details.Add(status);
                if (TryProperty(element, "members", out var members) && members.ValueKind == JsonValueKind.Array)
                    details.Add($"{members.GetArrayLength()} people");
                if (TryProperty(element, "drafts", out var drafts) && drafts.ValueKind == JsonValueKind.Array)
                    details.Add($"{drafts.GetArrayLength()} drafts");

                items.Add(new AgentEvidence
                {
                    Title = intent,
                    Detail = details.Count == 0 ? "Outreach batch." : string.Join(" · ", details) + ".",
                    Kind = "observed",
                    RefId = Id(element, "outreachBatchId"),
                    RefKind = "outreach"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromDigest(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            if (!TryProperty(root, "entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return items;

            foreach (var entry in entries.EnumerateArray())
            {
                var name = Text(entry, "personName");
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                var details = new List<string>();
                if (Text(entry, "band") is { } band) details.Add($"Band {band}");
                if (Number(entry, "urgency") is { } urgency) details.Add($"urgency {Math.Round(urgency)}");
                if (Text(entry, "suggestion") is { } suggestion) details.Add(suggestion);

                items.Add(new AgentEvidence
                {
                    Title = name!,
                    Detail = details.Count == 0 ? "Weekly digest entry." : string.Join(" · ", details),
                    Kind = "derived",
                    RefId = Id(entry, "personId"),
                    RefKind = "person"
                });
            }
            return items;
        }

        private static List<AgentEvidence> FromPerson(JsonElement root)
        {
            var evidence = PersonEvidence(root);
            return evidence == null ? new List<AgentEvidence>() : new List<AgentEvidence> { evidence };
        }

        private static List<AgentEvidence> FromPersonState(JsonElement root)
        {
            var evidence = PersonEvidence(root);
            if (evidence != null)
                return new List<AgentEvidence> { evidence };

            // Some state tools answer with measurements but no name; keep the
            // interpretation rather than inventing a person.
            if (Text(root, "interpretation") is { } interpretation)
            {
                return new List<AgentEvidence>
                {
                    new()
                    {
                        Title = "Cadence analysis",
                        Detail = interpretation,
                        Kind = "derived"
                    }
                };
            }
            return new List<AgentEvidence>();
        }

        private static List<AgentEvidence> FromGeneric(JsonElement root)
        {
            var items = new List<AgentEvidence>();
            foreach (var element in Objects(root))
            {
                var evidence = PersonEvidence(element);
                if (evidence == null && Text(element, "title") is { } title)
                {
                    evidence = new AgentEvidence
                    {
                        Title = title,
                        Detail = Truncate(Text(element, "detail") ?? Text(element, "description") ?? "From your data.", 140),
                        Kind = "observed"
                    };
                }
                if (evidence != null)
                    items.Add(evidence);
            }
            return items;
        }

        // ---- evidence model ---------------------------------------------------

        private static AgentEvidence? PersonEvidence(JsonElement person)
        {
            var name = Text(person, "name");
            if (string.IsNullOrWhiteSpace(name))
                return null;

            var details = new List<string>();
            if (FirstInArray(person, "organizations") is { } organization)
                details.Add(organization);
            if (FirstInArray(person, "roles") is { } role)
                details.Add(role);
            if (Text(person, "email") is { } email)
                details.Add(email);

            var nestedState = TryProperty(person, "state", out var state)
                && state.ValueKind == JsonValueKind.Object;
            details.AddRange(StateDetails(nestedState ? state : person));

            var hasDerivedState = nestedState
                || Number(person, "urgencyScore") != null
                || Number(person, "urgency") != null;

            return new AgentEvidence
            {
                Title = name!,
                Detail = details.Count == 0 ? "Matched your question." : string.Join(" · ", Distinct(details)),
                Kind = hasDerivedState ? "derived" : "observed",
                RefId = Id(person, "personId"),
                RefKind = "person"
            };
        }

        private static IEnumerable<string> StateDetails(JsonElement state)
        {
            if (Text(state, "band") is { } band)
                yield return $"Band {band}";
            if ((Number(state, "urgency") ?? Number(state, "urgencyScore")) is { } urgency)
                yield return $"urgency {Math.Round(urgency)}";
            if (Number(state, "interactionCount") is { } interactions)
                yield return $"{(int)interactions} interactions";
            if (Number(state, "silenceDays") is { } silence)
                yield return $"quiet {(int)silence}d";
        }

        private static List<AgentEvidence> Deduplicate(IEnumerable<AgentEvidence> candidates)
        {
            var result = new List<AgentEvidence>();
            var indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates)
            {
                var key = candidate.RefId != null
                    ? $"{candidate.RefKind}:{candidate.RefId}"
                    : $"{candidate.Title}:{candidate.Detail}";
                if (indexByKey.TryGetValue(key, out var existing))
                {
                    // Keep the richest detail for the same entity, at its first position.
                    if (candidate.Detail.Length > result[existing].Detail.Length)
                        result[existing] = candidate;
                    continue;
                }
                indexByKey[key] = result.Count;
                result.Add(candidate);
            }
            return result;
        }

        private static int MentionScore(string title, string answer)
        {
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(answer))
                return 0;
            if (Mentions(answer, title))
                return 2;

            const string Prefix = "Ex: ";
            if (title.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
                && Mentions(answer, title[Prefix.Length..]))
                return 2;

            var firstName = title.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (firstName is { Length: >= 4 } && Mentions(answer, firstName))
                return 1;
            return 0;
        }

        /// <summary>
        /// Whole-token match: "Org 1" must not count as mentioned inside
        /// "Org 10", or shorter names steal the ranking from the real match.
        /// </summary>
        private static bool Mentions(string text, string term) =>
            Regex.IsMatch(
                text,
                $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(term)}(?![\p{{L}}\p{{N}}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100));

        // ---- JSON helpers -----------------------------------------------------

        private static IEnumerable<JsonElement> Objects(JsonElement root)
        {
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                    if (element.ValueKind == JsonValueKind.Object)
                        yield return element;
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                yield return root;
            }
        }

        private static bool TryProperty(JsonElement element, string name, out JsonElement value)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty(name, out value))
                    return true;
                foreach (var property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        return true;
                    }
                }
            }
            value = default;
            return false;
        }

        private static string? Text(JsonElement element, string name) =>
            TryProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;

        private static double? Number(JsonElement element, string name)
        {
            if (!TryProperty(element, name, out var value) || value.ValueKind != JsonValueKind.Number)
                return null;
            return value.TryGetDouble(out var number) ? number : null;
        }

        private static Guid? Id(JsonElement element, string name)
        {
            var text = Text(element, name);
            return Guid.TryParse(text, out var id) ? id : null;
        }

        private static string? FirstInArray(JsonElement element, string name)
        {
            if (!TryProperty(element, name, out var array) || array.ValueKind != JsonValueKind.Array)
                return null;
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    return item.GetString();
            }
            return null;
        }

        private static IEnumerable<string> Distinct(IEnumerable<string> values) =>
            values.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase);

        private static string Truncate(string value, int max) =>
            value.Length <= max ? value : value[..max].TrimEnd() + "…";
    }
}
