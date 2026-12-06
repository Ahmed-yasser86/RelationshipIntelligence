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
    /// Contact lookup and search tools. Read-only.
    /// </summary>
    public sealed class PeopleTools
    {
        private readonly IPersonGetterService _persons;
        private readonly IPersonSearcherService _searcher;
        private readonly IRelationshipScoringService _scoring;

        public PeopleTools(
            IPersonGetterService persons,
            IPersonSearcherService searcher,
            IRelationshipScoringService scoring)
        {
            _persons = persons;
            _searcher = searcher;
            _scoring = scoring;
        }

        [KernelFunction, Description("Get one person's contact record: identity, organizations, roles, channels, tags, notes. Read-only.")]
        public async Task<string> GetPersonAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var person = await _persons.GetPersonByPersonId(id);
            if (person == null)
                return JsonSerializer.Serialize(new { observed = false, note = "No such contact." }, ToolJson.Options);
            return JsonSerializer.Serialize(person, ToolJson.Options);
        }

        [KernelFunction, Description("Search people by name. Returns candidates with ids, organizations, and roles for mapping confirmation. Read-only.")]
        public async Task<string> SearchPeopleAsync(
            [Description("Name or organization to search for.")] string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return JsonSerializer.Serialize(Array.Empty<object>(), ToolJson.Options);
            var result = await _searcher.SearchPersonsBy_Batched(query.Trim(), "Name", 1, 10);
            return JsonSerializer.Serialize(result.Items.Select(p => new
            {
                p.PersonId,
                p.Name,
                organizations = p.Circles.Select(c => c.Name),
                roles = p.ContactItemRoles.Select(r => r.Role)
            }), ToolJson.Options);
        }

        [KernelFunction, Description("List everyone at one organization (exact company match, case-insensitive). Shortcut for organization-only questions; for anything combined (calls since X, role, tag) use QueryContacts instead. Read-only.")]
        public async Task<string> ListOrganizationMembersAsync(
            [Description("Organization/company name, e.g. Proceedit.")] string organization)
        {
            if (string.IsNullOrWhiteSpace(organization))
                return JsonSerializer.Serialize(new { error = "Organization name is required." }, ToolJson.Options);
            var trimmed = organization.Trim();
            var result = await _searcher.SearchPersonsByCompositeFilter(
                new ContactsManger.Core.DTOs.PersonDTOs.PersonCompositeFilter { CircleName = trimmed }, 1, 200);
            if (result.TotalCount == 0)
                return JsonSerializer.Serialize(new { observed = true, count = 0, note = $"Nobody in your network is listed at '{trimmed}'." }, ToolJson.Options);
            return JsonSerializer.Serialize(new
            {
                observed = true,
                organization = trimmed,
                count = result.TotalCount,
                members = result.Items.Select(p => new
                {
                    p.PersonId,
                    p.Name,
                    organizations = p.Circles.Select(c => c.Name),
                    roles = p.ContactItemRoles.Select(r => r.Role)
                })
            }, ToolJson.Options);
        }

        [KernelFunction, Description("Find contacts by any combination of filters (ANDed) — the general contact-finder tool. Use it for EVERY who/which/list/show/find question about people: name, email, phone, organization (exact, case-insensitive), role, system tag, user tag, interaction type (Call/Email/Meeting/Message), contacted-since date (yyyy-MM-dd). Pass whatever the user named; leave the rest empty. Never answer 'I don't have' without calling this first. Read-only.")]
        public async Task<string> QueryContactsAsync(
            [Description("Name contains, or empty.")] string name = "",
            [Description("Email contains, or empty.")] string email = "",
            [Description("Phone contains, or empty.")] string phone = "",
            [Description("Organization exact name, or empty.")] string organization = "",
            [Description("Role contains, or empty.")] string role = "",
            [Description("System status tag contains, or empty.")] string systemTag = "",
            [Description("User-defined tag contains, or empty.")] string userTag = "",
            [Description("Interaction type Call/Email/Meeting/Message, or empty for any.")] string interactionType = "",
            [Description("Only people contacted on/after this date yyyy-MM-dd, or empty.")] string contactedSince = "",
            [Description("Maximum rows to return (1-200).")] int top = 50)
        {
            DateTime? since = null;
            if (!string.IsNullOrWhiteSpace(contactedSince)
                && DateTime.TryParse(contactedSince.Trim(), out var parsed))
                since = parsed.ToUniversalTime();
            var result = await _searcher.SearchPersonsByCompositeFilter(
                new ContactsManger.Core.DTOs.PersonDTOs.PersonCompositeFilter
                {
                    Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
                    Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
                    Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
                    CircleName = string.IsNullOrWhiteSpace(organization) ? null : organization.Trim(),
                    ContactItemRole = string.IsNullOrWhiteSpace(role) ? null : role.Trim(),
                    SystemStatusTagName = string.IsNullOrWhiteSpace(systemTag) ? null : systemTag.Trim(),
                    UserDefinedTagName = string.IsNullOrWhiteSpace(userTag) ? null : userTag.Trim(),
                    InteractionType = string.IsNullOrWhiteSpace(interactionType) ? null : interactionType.Trim(),
                    ContactedSinceUtc = since
                }, 1, Math.Clamp(top, 1, 200));
            var queue = await _scoring.GetQueueAsync(200);
            var states = queue.ToDictionary(q => q.PersonId);
            return JsonSerializer.Serialize(new
            {
                observed = true,
                count = result.TotalCount,
                members = result.Items.Select(p => new
                {
                    p.PersonId,
                    p.Name,
                    organizations = p.Circles.Select(c => c.Name),
                    roles = p.ContactItemRoles.Select(r => r.Role),
                    state = states.TryGetValue(p.PersonId, out var s)
                        ? new { s.Band, urgency = Math.Round(s.UrgencyScore), s.LastContactAtUtc } as object
                        : null
                })
            }, ToolJson.Options);
        }

        [KernelFunction, Description("Search relationships by name or organization across the network. Read-only.")]
        public async Task<string> SearchRelationshipsAsync(
            [Description("Name or organization to search for.")] string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return JsonSerializer.Serialize(Array.Empty<object>(), ToolJson.Options);
            var trimmed = query.Trim();
            var byName = await _searcher.SearchPersonsBy_Batched(trimmed, "Name", 1, 10);
            var queue = await _scoring.GetQueueAsync(200);
            var states = queue.ToDictionary(q => q.PersonId);
            return JsonSerializer.Serialize(byName.Items.Select(p => new
            {
                p.PersonId,
                p.Name,
                organizations = p.Circles.Select(c => c.Name),
                state = states.TryGetValue(p.PersonId, out var s)
                    ? new { s.Band, urgency = Math.Round(s.UrgencyScore), s.LastContactAtUtc } as object
                    : null
            }), ToolJson.Options);
        }
    }
}
