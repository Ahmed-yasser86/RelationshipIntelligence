using Microsoft.SemanticKernel;
using ServiceContracts;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Meeting lookup and listing tools. Read-only.
    /// </summary>
    public sealed class MeetingTools
    {
        private readonly IMeetingService _meetings;

        public MeetingTools(IMeetingService meetings)
        {
            _meetings = meetings;
        }

        [KernelFunction, Description("Get one meeting with participants, findings, brief, and status. Read-only.")]
        public async Task<string> GetMeetingAsync(
            [Description("The meeting id (Guid).")] string meetingId)
        {
            var id = ToolIds.Parse(meetingId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid meeting id." }, ToolJson.Options);
            try
            {
                var meeting = await _meetings.GetAsync(id.Value);
                return JsonSerializer.Serialize(meeting, ToolJson.Options);
            }
            catch (KeyNotFoundException)
            {
                return JsonSerializer.Serialize(new { observed = false, note = "No such meeting." }, ToolJson.Options);
            }
        }

        [KernelFunction, Description("Get meetings logged for one person, newest first. Read-only.")]
        public async Task<string> GetMeetingHistoryAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            try
            {
                var meetings = await _meetings.ListMeetingsForPersonAsync(id.Value);
                return JsonSerializer.Serialize(meetings.Select(m => new
                {
                    m.MeetingId,
                    m.Title,
                    m.OccurredAtUtc,
                    m.ActualOccurredAtUtc,
                    m.Status,
                    people = m.People.Count,
                    findings = m.Findings.Count
                }), ToolJson.Options);
            }
            catch (KeyNotFoundException)
            {
                return JsonSerializer.Serialize(new { observed = false, note = "No such contact." }, ToolJson.Options);
            }
        }

        [KernelFunction, Description("List meetings, optionally for one person only. Filter by status (Preparation/Draft/Processing/Processed/Confirmed/Discarded, empty for all) and since date (yyyy-MM-dd, empty for all time). Powers 'what meetings did I have / what is planned' questions. Read-only.")]
        public async Task<string> ListMeetingsAsync(
            [Description("The person's id (Guid), or empty for everyone.")] string personId = "",
            [Description("Meeting status, or empty for all.")] string status = "",
            [Description("Only meetings on/after this date yyyy-MM-dd, or empty.")] string since = "")
        {
            List<ServiceContracts.DTOs.MeetingDTOs.MeetingResponse> meetings;
            if (ToolIds.Parse(personId) is Guid id)
                meetings = await _meetings.ListMeetingsForPersonAsync(id);
            else
                meetings = await _meetings.ListAsync();
            if (!string.IsNullOrWhiteSpace(status)
                && Enum.TryParse<Entities.MeetingStatus>(status.Trim(), true, out var parsed))
                meetings = meetings.Where(m => m.Status == parsed).ToList();
            if (!string.IsNullOrWhiteSpace(since)
                && DateTime.TryParse(since.Trim(), out var sinceDate))
            {
                var cutoff = sinceDate.ToUniversalTime();
                meetings = meetings.Where(m =>
                    (m.ActualOccurredAtUtc ?? m.OccurredAtUtc).ToUniversalTime() >= cutoff).ToList();
            }
            return JsonSerializer.Serialize(meetings
                .OrderByDescending(m => m.ActualOccurredAtUtc ?? m.OccurredAtUtc)
                .Take(50)
                .Select(m => new
                {
                    m.MeetingId,
                    m.Title,
                    m.OccurredAtUtc,
                    m.ActualOccurredAtUtc,
                    m.Status,
                    people = m.People.Count,
                    findings = m.Findings.Count
                }), ToolJson.Options);
        }
    }
}
