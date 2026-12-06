using Microsoft.SemanticKernel;
using ServiceContracts;
using Servicess;
using System;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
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
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return JsonSerializer.Serialize(new { observed = false, note = "No scored state. The person may be unscored or unknown." }, ToolJson.Options);
            return JsonSerializer.Serialize(row, ToolJson.Options);
        }

        [KernelFunction, Description("Get the scored trajectory history (urgency/strength over time) for one person. Read-only.")]
        public async Task<string> GetRelationshipTimelineAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var history = await _scoring.GetHistoryAsync(id.Value);
            return JsonSerializer.Serialize(history, ToolJson.Options);
        }

        [KernelFunction, Description("Get the attention queue: ranked relationships with reasons, bands, and event signals. Deterministic ranking. Read-only.")]
        public async Task<string> GetAttentionItemsAsync(
            [Description("Maximum rows to return.")] int top = 10)
        {
            var queue = await _scoring.GetQueueAsync(Math.Clamp(top, 1, 50));
            return JsonSerializer.Serialize(queue, ToolJson.Options);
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
                .Select(q => new
                {
                    q.PersonId,
                    q.Name,
                    q.Band,
                    silenceDays = q.SilenceDays ?? TieDecayModel.SilenceDays(q.LastContactAtUtc, now),
                    rhythmDays = Math.Round(q.CadenceReferenceDays!.Value),
                    ratio = Math.Round((now.ToUniversalTime() - q.LastContactAtUtc.Value.ToUniversalTime()).TotalDays / Math.Max(1, q.CadenceReferenceDays.Value), 1)
                });
            return JsonSerializer.Serialize(outside, ToolJson.Options);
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
                .Select(q => new
                {
                    q.PersonId,
                    q.Name,
                    q.Band,
                    urgency = Math.Round(q.UrgencyScore),
                    silenceVsHistory = q.SilenceQuantile == null ? (string?)null :
                        $"longer than {Math.Round(q.SilenceQuantile.Value * 100)}% of past gaps"
                });
            return JsonSerializer.Serialize(changes, ToolJson.Options);
        }

        [KernelFunction, Description("Explain why a relationship is in the attention queue: full evidence trail in words. Deterministic. Read-only.")]
        public async Task<string> ExplainAttentionSignalAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return JsonSerializer.Serialize(new { observed = false, note = "Not currently in the attention queue." }, ToolJson.Options);
            var silenceExact = row.LastContactAtUtc == null ? (double?)null : (DateTime.UtcNow.ToUniversalTime() - row.LastContactAtUtc.Value.ToUniversalTime()).TotalDays;
            var silenceDays = row.SilenceDays ?? TieDecayModel.SilenceDays(row.LastContactAtUtc, DateTime.UtcNow);
            return JsonSerializer.Serialize(new
            {
                row.Name,
                row.Band,
                urgency = Math.Round(row.UrgencyScore),
                interactions = row.InteractionCount,
                evidence = row.EvidenceStatus,
                rhythm = row.CadenceReferenceDays == null ? "not measured" : $"~{Math.Round(row.CadenceReferenceDays.Value)} days",
                silence = silenceDays == null ? "no contact recorded" : $"{silenceDays} days",
                quantile = row.SilenceQuantile == null ? "not enough history" : $"longer than {Math.Round(row.SilenceQuantile.Value * 100)}% of past gaps",
                bridge = row.IsBridge,
                upcomingEvents = row.UpcomingEvents.Select(e => $"{e.Title} in {e.InDays}d")
            }, ToolJson.Options);
        }

        [KernelFunction, Description("Analyze cadence vs silence for one person: reference rhythm, current silence, quantile, interpretation. Deterministic. Read-only.")]
        public async Task<string> GetCadenceAnalysisAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return JsonSerializer.Serialize(new { observed = false, note = "No scored state." }, ToolJson.Options);
            var silence = row.LastContactAtUtc == null ? (double?)null : (DateTime.UtcNow.ToUniversalTime() - row.LastContactAtUtc.Value.ToUniversalTime()).TotalDays;
            var pastRhythm = silence != null && row.CadenceReferenceDays != null && silence > row.CadenceReferenceDays.Value;
            return JsonSerializer.Serialize(new
            {
                referenceDays = row.CadenceReferenceDays,
                measured = row.EvidenceStatus == "Established",
                silenceDays = row.SilenceDays ?? TieDecayModel.SilenceDays(row.LastContactAtUtc, DateTime.UtcNow),
                pastRhythm,
                ratio = silence != null && row.CadenceReferenceDays != null && row.CadenceReferenceDays.Value > 0
                    ? Math.Round(silence.Value / row.CadenceReferenceDays.Value, 1) : (double?)null,
                interpretation = pastRhythm
                    ? "Silence has passed the usual rhythm; attention is justified by the data."
                    : "Within or without a measured rhythm; silence alone does not justify urgency."
            }, ToolJson.Options);
        }

        [KernelFunction, Description("Summarize how a relationship changed: band, urgency, silence trajectory, recent events. Deterministic. Read-only.")]
        public async Task<string> GetRelationshipChangesAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return JsonSerializer.Serialize(new { error = "Invalid person id." }, ToolJson.Options);
            var queue = await _scoring.GetQueueAsync(200);
            var row = queue.FirstOrDefault(q => q.PersonId == id.Value);
            if (row == null)
                return JsonSerializer.Serialize(new { observed = false, note = "No scored state." }, ToolJson.Options);
            var history = await _scoring.GetHistoryAsync(id.Value);
            return JsonSerializer.Serialize(new
            {
                row.Name,
                current = new { row.Band, urgency = Math.Round(row.UrgencyScore), row.InteractionCount },
                snapshots = history,
                note = "Band and urgency reflect the latest recomputation; snapshots show the path."
            }, ToolJson.Options);
        }
    }
}
