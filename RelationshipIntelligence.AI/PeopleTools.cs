using Microsoft.SemanticKernel;
using ServiceContracts;
using System;
using System.ComponentModel;
using System.Linq;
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
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var person = await _persons.GetPersonByPersonId(id);
            if (person == null)
                return ToolJson.Serialize(new ToolResults.Observation(false, "No such contact."));
            return ToolJson.Serialize(person);
        }

        [KernelFunction, Description("Search people by name. Returns candidates with ids, organizations, and roles for mapping confirmation. Read-only.")]
        public async Task<string> SearchPeopleAsync(
            [Description("Name or organization to search for.")] string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return ToolJson.Serialize(Array.Empty<ToolResults.People.Match>());
            var result = await _searcher.SearchPersonsBy_Batched(query.Trim(), "Name", 1, 10);
            return ToolJson.Serialize(result.Items.Select(p => new ToolResults.People.Match(
                p.PersonId,
                p.Name,
                p.Circles.Select(c => c.Name),
                p.ContactItemRoles.Select(r => r.Role))));
        }

        [KernelFunction, Description("List everyone at one organization (exact company match, case-insensitive). Shortcut for organization-only questions; for anything combined (calls since X, role, tag) use QueryContacts instead. Read-only.")]
        public async Task<string> ListOrganizationMembersAsync(
            [Description("Organization/company name, e.g. Proceedit.")] string organization)
        {
            if (string.IsNullOrWhiteSpace(organization))
                return ToolJson.Serialize(new ToolResults.Failure("Organization name is required."));
            var trimmed = organization.Trim();
            var result = await _searcher.SearchPersonsByCompositeFilter(
                new ContactsManger.Core.DTOs.PersonDTOs.PersonCompositeFilter { CircleName = trimmed }, 1, 200);
            if (result.TotalCount == 0)
                return ToolJson.Serialize(new ToolResults.People.EmptyOrganizationMembers(
                    true, 0, $"Nobody in your network is listed at '{trimmed}'."));
            return ToolJson.Serialize(new ToolResults.People.OrganizationMembers(
                true,
                trimmed,
                result.TotalCount,
                result.Items.Select(p => new ToolResults.People.Match(
                    p.PersonId,
                    p.Name,
                    p.Circles.Select(c => c.Name),
                    p.ContactItemRoles.Select(r => r.Role)))));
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
            return ToolJson.Serialize(new ToolResults.People.QueryResult(
                true,
                result.TotalCount,
                result.Items.Select(p => new ToolResults.People.MatchWithState(
                    p.PersonId,
                    p.Name,
                    p.Circles.Select(c => c.Name),
                    p.ContactItemRoles.Select(r => r.Role),
                    states.TryGetValue(p.PersonId, out var s)
                        ? new ToolResults.People.State(s.Band, Math.Round(s.UrgencyScore), s.LastContactAtUtc)
                        : null))));
        }

        [KernelFunction, Description("Search relationships by name or organization across the network. Read-only.")]
        public async Task<string> SearchRelationshipsAsync(
            [Description("Name or organization to search for.")] string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return ToolJson.Serialize(Array.Empty<ToolResults.People.RelationshipMatch>());
            var trimmed = query.Trim();
            var byName = await _searcher.SearchPersonsBy_Batched(trimmed, "Name", 1, 10);
            var queue = await _scoring.GetQueueAsync(200);
            var states = queue.ToDictionary(q => q.PersonId);
            return ToolJson.Serialize(byName.Items.Select(p => new ToolResults.People.RelationshipMatch(
                p.PersonId,
                p.Name,
                p.Circles.Select(c => c.Name),
                states.TryGetValue(p.PersonId, out var s)
                    ? new ToolResults.People.State(s.Band, Math.Round(s.UrgencyScore), s.LastContactAtUtc)
                    : null)));
        }
    }
}
