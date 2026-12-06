using Entities;
using Microsoft.SemanticKernel;
using ServiceContracts;
using ServiceContracts.DTOs.AgentDTOs;
using ServiceContracts.DTOs.CopilotDTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// The outreach lane: build a reviewable batch, narrow it to named people,
    /// set a channel or instruction, and draft only for the remaining members.
    /// </summary>
    public sealed class CopilotOutreachFlow
    {
        private readonly IOutreachService _outreach;
        private readonly ICopilotService _copilot;
        private readonly CopilotPersonResolver _people;
        private readonly CopilotConversationalFlow _conversation;

        public CopilotOutreachFlow(
            IOutreachService outreach,
            ICopilotService copilot,
            CopilotPersonResolver people,
            CopilotConversationalFlow conversation)
        {
            _outreach = outreach;
            _copilot = copilot;
            _people = people;
            _conversation = conversation;
        }

        public async Task HandleAsync(
            Kernel kernel,
            AgentSession session,
            AgentChatRequest request,
            AgentResponse response,
            CancellationToken cancellationToken)
        {
            var message = request.Message.Trim();

            if (session.BatchId == null)
            {
                var parsed = await _copilot.ParseOutreachIntentAsync(message, null, cancellationToken);
                if (parsed.NeedsClarification && parsed.KeepPersonNames.Count == 0 && parsed.RemovePersonNames.Count == 0)
                {
                    response.Text += parsed.ClarificationPrompt ?? "Tell me who you want to reach.";
                    response.NeedsInput = new AgentClarification { Prompt = "Who should be included?", Options = new List<string>() };
                    session.CurrentTask = "outreach";
                    return;
                }

                ServiceContracts.DTOs.OutreachDTOs.OutreachBatchResponse batch;
                try
                {
                    if (parsed.KeepPersonNames.Count > 0)
                    {
                        // An explicit "message Mohamed" beats signal guesses:
                        // resolve each name to exactly one contact first.
                        var picked = new List<Guid>();
                        foreach (var name in parsed.KeepPersonNames)
                        {
                            var resolution = await _people.ResolveOneAsync(name);
                            if (resolution.Id == null)
                            {
                                response.Text += resolution.Message;
                                return;
                            }
                            picked.Add(resolution.Id.Value);
                        }
                        batch = await _outreach.BuildFromPersonsAsync(new ServiceContracts.DTOs.OutreachDTOs.BuildBatchFromPersonsRequest
                        {
                            PersonIds = picked.Distinct().ToList(),
                            Intent = string.IsNullOrWhiteSpace(parsed.IntentText) ? "Reconnect" : parsed.IntentText
                        });
                    }
                    else
                    {
                        batch = await _outreach.BuildFromSignalsAsync(new ServiceContracts.DTOs.OutreachDTOs.BuildBatchFromSignalsRequest
                        {
                            SignalFilters = parsed.SignalFilters,
                            TimeWindowDays = parsed.TimeWindowDays,
                            MaxMembers = 12,
                            Intent = string.IsNullOrWhiteSpace(parsed.IntentText) ? "Reconnect" : parsed.IntentText,
                            CompanyName = parsed.CompanyName
                        });
                    }
                }
                catch (ArgumentException ex)
                {
                    response.Text += ex.Message;
                    return;
                }

                if (parsed.RemovePersonNames.Count > 0)
                {
                    var removal = await ApplyRefinementAsync(batch, Array.Empty<string>(), parsed.RemovePersonNames);
                    if (!removal.CanApply)
                    {
                        response.Text += removal.Message;
                        return;
                    }
                    batch = await _outreach.GetAsync(batch.OutreachBatchId);
                }

                session.BatchId = batch.OutreachBatchId;
                session.CurrentTask = "outreach";
                session.SelectedPersonIds.Clear();
                session.SelectedPersonIds.AddRange(batch.Members.Where(m => !m.Excluded).Select(m => m.PersonId));

                if (batch.Members.Count == 0)
                {
                    response.Text += "No one currently matches those signals. Try a wider window or different signals.";
                    return;
                }

                response.Text += $"I found {batch.Members.Count} {(batch.Members.Count == 1 ? "person" : "people")} worth considering: " +
                    string.Join("; ", batch.Members.Take(5).Select(m => $"{m.PersonName} — {m.Reason}")) +
                    (batch.Members.Count > 5 ? $", and {batch.Members.Count - 5} more." : ".") +
                    " Tell me who to remove, or say continue to set up the message.";
                foreach (var member in batch.Members.Take(8))
                    response.Citations.Add(new CopilotCitation { Kind = "person", Id = member.PersonId, Label = member.PersonName ?? "contact" });
                response.Actions.Add(new AgentAction { Kind = "open-batch", Label = "Review in outreach", Payload = batch.OutreachBatchId.ToString() });
                return;
            }

            var batchState = await _outreach.GetAsync(session.BatchId.Value);

            if (message.Contains("approve", StringComparison.OrdinalIgnoreCase))
            {
                var reviewable = batchState.Drafts.Where(d => d.Status == Entities.DraftStatus.Draft || d.Status == Entities.DraftStatus.Edited).ToList();
                if (reviewable.Count == 0)
                {
                    response.Text += "There is nothing ready to approve. Generate drafts first, review them, then approve.";
                    return;
                }
                response.Text += $"Ready to approve {reviewable.Count} draft(s): " +
                    string.Join("; ", reviewable.Take(5).Select(d => $"{d.PersonName} via {d.Channel}")) +
                    ". Approving marks them reviewed — nothing sends by itself. Say \"approve now\" to confirm.";
                session.PendingApprovals.Add("approve-batch:" + batchState.OutreachBatchId);
                response.Actions.Add(new AgentAction { Kind = "approve-batch", Label = $"Approve {reviewable.Count} drafts", Payload = batchState.OutreachBatchId.ToString() });
                return;
            }

            if (message.Contains("approve now", StringComparison.OrdinalIgnoreCase)
                && session.PendingApprovals.Any(p => p.StartsWith("approve-batch:")))
            {
                var approved = await _outreach.ApproveAsync(batchState.OutreachBatchId, null);
                session.PendingApprovals.RemoveAll(p => p.StartsWith("approve-batch:"));
                response.Text += $"Approved {approved.Drafts.Count(d => d.Status == Entities.DraftStatus.Approved)} draft(s). Nothing was sent — log each conversation as an interaction when it happens so the relationship learns from it.";
                return;
            }

            if (message.Contains("prepare", StringComparison.OrdinalIgnoreCase) || message.Contains("draft", StringComparison.OrdinalIgnoreCase))
            {
                var withDrafts = await _outreach.GenerateDraftsAsync(batchState.OutreachBatchId);
                var activePersonIds = withDrafts.Members
                    .Where(m => !m.Excluded)
                    .Select(m => m.PersonId)
                    .ToHashSet();
                var activeDrafts = withDrafts.Drafts
                    .Where(d => activePersonIds.Contains(d.PersonId))
                    .ToList();
                response.Text += $"Prepared {activeDrafts.Count} personalized draft(s), each grounded in that person's context. Review them here or open the batch to edit, regenerate, or approve individually.";
                foreach (var draft in activeDrafts.Take(5))
                    response.Evidence.Add(new AgentEvidence
                    {
                        Title = $"Draft for {draft.PersonName}",
                        Detail = (draft.Body ?? string.Empty).Length > 220 ? draft.Body.Substring(0, 220) + "…" : draft.Body ?? string.Empty,
                        Kind = "suggested",
                        RefId = draft.CommunicationDraftId,
                        RefKind = "draft"
                    });
                response.Actions.Add(new AgentAction { Kind = "open-batch", Label = "Review drafts", Payload = batchState.OutreachBatchId.ToString() });
                return;
            }

            var channel = DetectChannel(message);
            if (channel != null)
            {
                await _outreach.UpdateSettingsAsync(batchState.OutreachBatchId, new ServiceContracts.DTOs.OutreachDTOs.BatchSettingsRequest
                {
                    Channel = channel.Value,
                    Intent = batchState.Intent
                });
                session.Channel = channel.Value.ToString();
                response.Text += $"Channel set to {channel.Value} for everyone without an individual override. What should the messages aim for — reconnect, follow up, check in?";
                return;
            }

            if (message.Length > 3)
            {
                // Follow-ups can narrow the batch ("only Mohamed", "remove Tarek").
                // The model extracts names only; the deterministic planner decides
                // who stays and never guesses on an ambiguous name.
                var activeNames = batchState.Members
                    .Where(m => !m.Excluded)
                    .Select(m => m.PersonName ?? "contact")
                    .ToList();
                var refinement = await _copilot.ParseOutreachIntentAsync(message, activeNames, cancellationToken);
                var plan = await ApplyRefinementAsync(batchState, refinement.KeepPersonNames, refinement.RemovePersonNames);
                if (!string.IsNullOrWhiteSpace(plan.Message))
                {
                    if (plan.CanApply)
                    {
                        var updated = await _outreach.GetAsync(batchState.OutreachBatchId);
                        session.SelectedPersonIds.Clear();
                        session.SelectedPersonIds.AddRange(updated.Members.Where(m => !m.Excluded).Select(m => m.PersonId));
                        foreach (var member in updated.Members.Where(m => !m.Excluded))
                            response.Citations.Add(new CopilotCitation { Kind = "person", Id = member.PersonId, Label = member.PersonName ?? "contact" });
                    }
                    response.Text += plan.Message;
                    return;
                }

                await _outreach.UpdateSettingsAsync(batchState.OutreachBatchId, new ServiceContracts.DTOs.OutreachDTOs.BatchSettingsRequest
                {
                    Channel = batchState.Channel,
                    Intent = batchState.Intent,
                    GlobalInstruction = message.Trim().Length > 1000 ? message.Trim()[..1000] : message.Trim()
                });
                session.GlobalInstruction = message.Trim();
                response.Text += "Applied that instruction to the whole batch. Say \"prepare\" when ready and I'll draft each message.";
                return;
            }

            await _conversation.HandleAsync(kernel, session, request, response, cancellationToken);
        }

        /// <summary>
        /// Narrows a batch to the people the user named. Returns the plan so the
        /// caller can explain unmatched or ambiguous names instead of acting.
        /// </summary>
        private async Task<OutreachRefinementPlan> ApplyRefinementAsync(
            ServiceContracts.DTOs.OutreachDTOs.OutreachBatchResponse batch,
            IReadOnlyList<string> keepNames,
            IReadOnlyList<string> removeNames)
        {
            var plan = OutreachRefinementPlanner.Plan(
                batch.Members
                    .Select(m => new OutreachMemberRef(m.OutreachBatchMemberId, m.PersonId, m.PersonName, m.Excluded))
                    .ToList(),
                keepNames,
                removeNames);
            if (!plan.CanApply)
                return plan;

            foreach (var member in batch.Members)
            {
                var exclude = plan.ExcludeMemberIds.Contains(member.OutreachBatchMemberId);
                if (member.Excluded == exclude)
                    continue;
                await _outreach.UpdateMemberAsync(
                    batch.OutreachBatchId,
                    member.OutreachBatchMemberId,
                    new ServiceContracts.DTOs.OutreachDTOs.MemberOverrideRequest
                    {
                        // UpdateMemberAsync writes every override field, so carry
                        // the existing ones forward instead of wiping them.
                        ChannelOverride = member.ChannelOverride,
                        IntentOverride = member.IntentOverride,
                        CustomInstruction = member.CustomInstruction,
                        Excluded = exclude,
                        SkipFutureSuggestions = member.SkipFutureSuggestions
                    });
            }
            return plan;
        }

        private static Entities.OutreachChannel? DetectChannel(string message)
        {
            var lower = message.ToLowerInvariant();
            if (lower.Contains("linkedin")) return Entities.OutreachChannel.LinkedIn;
            if (lower.Contains("email")) return Entities.OutreachChannel.Email;
            if (lower.Contains("text")) return Entities.OutreachChannel.Text;
            if (lower.Contains("call")) return Entities.OutreachChannel.CallPrep;
            return null;
        }
    }
}
