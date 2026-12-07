using ServiceContracts.DTOs;
using System;
using System.Collections.Generic;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Typed wire payloads for the relationship tools. Property names are the
    /// wire contract: the model reads them by name. Each record mirrors the
    /// JSON shape that was previously produced from an anonymous object, so
    /// nullable members are written exactly where the anonymous object always
    /// declared them (System.Text.Json writes nulls by default).
    /// </summary>
    internal static class ToolResults
    {
        /// <summary>A call that could not run.</summary>
        internal sealed record Failure(string Error);

        /// <summary>A call that ran but observed nothing.</summary>
        internal sealed record Observation(bool Observed, string Note);

        internal static class People
        {
            internal sealed record Match(
                Guid PersonId,
                string Name,
                IEnumerable<string> Organizations,
                IEnumerable<string> Roles);

            internal sealed record State(
                string Band,
                double Urgency,
                DateTime? LastContactAtUtc);

            internal sealed record MatchWithState(
                Guid PersonId,
                string Name,
                IEnumerable<string> Organizations,
                IEnumerable<string> Roles,
                State? State);

            internal sealed record RelationshipMatch(
                Guid PersonId,
                string Name,
                IEnumerable<string> Organizations,
                State? State);

            internal sealed record QueryResult(
                bool Observed,
                int Count,
                IEnumerable<MatchWithState> Members);

            internal sealed record OrganizationMembers(
                bool Observed,
                string Organization,
                int Count,
                IEnumerable<Match> Members);

            internal sealed record EmptyOrganizationMembers(
                bool Observed,
                int Count,
                string Note);
        }

        internal static class Scoring
        {
            internal sealed record OutsideCadence(
                Guid PersonId,
                string Name,
                string Band,
                int? SilenceDays,
                double RhythmDays,
                double Ratio);

            internal sealed record RecentChange(
                Guid PersonId,
                string Name,
                string Band,
                double Urgency,
                string? SilenceVsHistory);

            internal sealed record AttentionExplanation(
                string Name,
                string Band,
                double Urgency,
                int Interactions,
                string Evidence,
                string Rhythm,
                string Silence,
                string Quantile,
                bool Bridge,
                IEnumerable<string> UpcomingEvents);

            internal sealed record CadenceAnalysis(
                double? ReferenceDays,
                bool Measured,
                int? SilenceDays,
                bool PastRhythm,
                double? Ratio,
                string Interpretation);

            internal sealed record CurrentState(
                string Band,
                double Urgency,
                int InteractionCount);

            internal sealed record Changes(
                string Name,
                CurrentState Current,
                RelationshipStateHistoryResponse Snapshots,
                string Note);
        }

        internal static class Events
        {
            internal sealed record UpcomingImportant(
                string? PersonName,
                string Title,
                int InDays,
                int Importance,
                string Silence);
        }

        internal static class Memory
        {
            internal sealed record Commitment(
                string Person,
                string Title,
                string? Detail);

            internal sealed record FollowUp(
                string Person,
                Guid PersonId,
                string Title,
                string? Detail);
        }

        internal static class Meetings
        {
            internal sealed record Summary(
                Guid MeetingId,
                string Title,
                DateTime OccurredAtUtc,
                DateTime? ActualOccurredAtUtc,
                Entities.MeetingStatus Status,
                int People,
                int Findings);
        }

        internal static class Organizations
        {
            internal sealed record Summary(
                Guid CircleId,
                string Name,
                int MemberCount);

            internal sealed record Listing(
                bool Observed,
                int Count,
                IEnumerable<Summary> Organizations);
        }

        internal static class Outreach
        {
            internal sealed record Member(
                Guid PersonId,
                string? PersonName,
                string Reason,
                bool Excluded);

            internal sealed record Draft(
                Guid CommunicationDraftId,
                Guid PersonId,
                string? PersonName,
                Entities.OutreachChannel Channel,
                Entities.DraftStatus Status);

            internal sealed record Batch(
                Guid OutreachBatchId,
                string Intent,
                Entities.OutreachChannel Channel,
                Entities.BatchStatus Status,
                DateTime CreatedAtUtc,
                IEnumerable<Member> Members,
                IEnumerable<Draft> Drafts);
        }

        internal static class Preferences
        {
            internal sealed record Reminder(
                Guid PersonId,
                string State);
        }

        internal static class Digest
        {
            internal sealed record Entry(
                Guid PersonId,
                string PersonName,
                string Band,
                double Urgency,
                string Suggestion);

            internal sealed record Payload(
                DateTime WeekStartUtc,
                double NetworkHealth,
                IEnumerable<Entry> Entries);
        }

        internal static class Network
        {
            internal sealed record Neighbor(
                Guid PersonId,
                string Name,
                string Reason);

            internal sealed record Context(
                NetworkNodeResponse Node,
                IEnumerable<Neighbor> Neighbors);

            internal sealed record Cluster(
                int Size,
                IEnumerable<string> Members);
        }

        internal static class Review
        {
            internal sealed record Suggestion(
                string Type,
                string? Person,
                Guid? PersonId,
                string Kind,
                string Title);
        }
    }
}
