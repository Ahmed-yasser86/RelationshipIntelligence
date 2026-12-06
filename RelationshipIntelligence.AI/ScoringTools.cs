using Microsoft.SemanticKernel;
using ServiceContracts;
using Servicess;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Relationship state, attention and cadence tools. Deterministic
    /// scoring output only. Read-only.
    /// </summary>
    public sealed class ScoringTools
    {
        private readonly IRelationshipScoringService _scoring;

        public ScoringTools(IRelationshipScoringService scoring)
        {
            _scoring = scoring;
        }

        [KernelFunction, Description("Get the scored relationship state: band, urgency, cadence, silence, strength, evidence status. Deterministic model output. Read-only.")]
        public async Task<string> GetRelationshipStateAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return ToolJson.Serialize(new ToolResults.Observation(false, "No scored state. The person may be unscored or unknown."));
            return ToolJson.Serialize(row);
        }

        [KernelFunction, Description("Get the scored trajectory history (urgency/strength over time) for one person. Read-only.")]
        public async Task<string> GetRelationshipTimelineAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var history = await _scoring.GetHistoryAsync(id.Value);
            return ToolJson.Serialize(history);
        }

        [KernelFunction, Description("Get the attention queue: ranked relationships with reasons, bands, and event signals. Deterministic ranking. Read-only.")]
        public async Task<string> GetAttentionItemsAsync(
            [Description("Maximum rows to return.")] int top = 10)
        {
            var queue = await _scoring.GetQueueAsync(Math.Clamp(top, 1, 50));
            return ToolJson.Serialize(queue);
        }

        [KernelFunction, Description("Find relationships whose silence exceeds their own measured rhythm. Deterministic. Read-only.")]
        public async Task<string> FindRelationshipsOutsideCadenceAsync(
            [Description("Maximum rows to return.")] int top = 10)
        {
            var queue = await _scoring.GetQueueAsync(200);
            var now = DateTime.UtcNow;
            var outside = queue
                .Where(q => q.CadenceReferenceDays != null && q.LastContactAtUtc != null
                    && (now.ToUniversalTime() - q.LastContactAtUtc.Value.ToUniversalTime()).TotalDays > q.CadenceReferenceDays.Value)
                .OrderByDescending(q => (now.ToUniversalTime() - q.LastContactAtUtc!.Value.ToUniversalTime()).TotalDays / Math.Max(1, q.CadenceReferenceDays!.Value))
                .Take(Math.Clamp(top, 1, 50))
                .Select(q => new ToolResults.Scoring.OutsideCadence(
                    q.PersonId,
                    q.Name,
                    q.Band,
                    q.SilenceDays ?? TieDecayModel.SilenceDays(q.LastContactAtUtc, now),
                    Math.Round(q.CadenceReferenceDays!.Value),
                    Math.Round((now.ToUniversalTime() - q.LastContactAtUtc.Value.ToUniversalTime()).TotalDays / Math.Max(1, q.CadenceReferenceDays.Value), 1)));
            return ToolJson.Serialize(outside);
        }

        [KernelFunction, Description("Find relationships with recent trajectory movement using consecutive state snapshots. Read-only.")]
        public async Task<string> FindRecentRelationshipChangesAsync(
            [Description("Maximum rows to return.")] int top = 10)
        {
            var queue = await _scoring.GetQueueAsync(200);
            var changes = queue
                .Where(q => q.SilenceQuantile != null)
                .OrderByDescending(q => q.UrgencyScore)
                .Take(Math.Clamp(top, 1, 50))
                .Select(q => new ToolResults.Scoring.RecentChange(
                    q.PersonId,
                    q.Name,
                    q.Band,
                    Math.Round(q.UrgencyScore),
                    q.SilenceQuantile == null ? null :
                        $"longer than {Math.Round(q.SilenceQuantile.Value * 100)}% of past gaps"));
            return ToolJson.Serialize(changes);
        }

        [KernelFunction, Description("Explain why a relationship is in the attention queue: full evidence trail in words. Deterministic. Read-only.")]
        public async Task<string> ExplainAttentionSignalAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return ToolJson.Serialize(new ToolResults.Observation(false, "Not currently in the attention queue."));
            var silenceDays = row.SilenceDays ?? TieDecayModel.SilenceDays(row.LastContactAtUtc, DateTime.UtcNow);
            return ToolJson.Serialize(new ToolResults.Scoring.AttentionExplanation(
                row.Name,
                row.Band,
                Math.Round(row.UrgencyScore),
                row.InteractionCount,
                row.EvidenceStatus,
                row.CadenceReferenceDays == null ? "not measured" : $"~{Math.Round(row.CadenceReferenceDays.Value)} days",
                silenceDays == null ? "no contact recorded" : $"{silenceDays} days",
                row.SilenceQuantile == null ? "not enough history" : $"longer than {Math.Round(row.SilenceQuantile.Value * 100)}% of past gaps",
                row.IsBridge,
                row.UpcomingEvents.Select(e => $"{e.Title} in {e.InDays}d")));
        }

        [KernelFunction, Description("Analyze cadence vs silence for one person: reference rhythm, current silence, quantile, interpretation. Deterministic. Read-only.")]
        public async Task<string> GetCadenceAnalysisAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return ToolJson.Serialize(new ToolResults.Observation(false, "No scored state."));
            var silence = row.LastContactAtUtc == null ? (double?)null : (DateTime.UtcNow.ToUniversalTime() - row.LastContactAtUtc.Value.ToUniversalTime()).TotalDays;
            var pastRhythm = silence != null && row.CadenceReferenceDays != null && silence > row.CadenceReferenceDays.Value;
            var ratio = silence != null && row.CadenceReferenceDays != null && row.CadenceReferenceDays.Value > 0
                ? Math.Round(silence.Value / row.CadenceReferenceDays.Value, 1) : (double?)null;
            return ToolJson.Serialize(new ToolResults.Scoring.CadenceAnalysis(
                row.CadenceReferenceDays,
                row.EvidenceStatus == "Established",
                row.SilenceDays ?? TieDecayModel.SilenceDays(row.LastContactAtUtc, DateTime.UtcNow),
                pastRhythm,
                ratio,
                pastRhythm
                    ? "Silence has passed the usual rhythm; attention is justified by the data."
                    : "Within or without a measured rhythm; silence alone does not justify urgency."));
        }

        [KernelFunction, Description("Summarize how a relationship changed: band, urgency, silence trajectory, recent events. Deterministic. Read-only.")]
        public async Task<string> GetRelationshipChangesAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return ToolJson.Serialize(new ToolResults.Observation(false, "No scored state."));
            var history = await _scoring.GetHistoryAsync(id.Value);
            return ToolJson.Serialize(new ToolResults.Scoring.Changes(
                row.Name,
                new ToolResults.Scoring.CurrentState(row.Band, Math.Round(row.UrgencyScore), row.InteractionCount),
                history,
                "Band and urgency reflect the latest recomputation; snapshots show the path."));
        }
    }
}
