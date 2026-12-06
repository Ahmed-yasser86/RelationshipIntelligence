using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Servicess;
using ServiceContracts;
using ServiceContracts.DTOs.AgentDTOs;
using ServiceContracts.DTOs.CopilotDTOs;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// The open-ended answer lane: one model turn with tools, then evidence
    /// derived from what that turn actually read.
    /// </summary>
    public sealed class CopilotConversationalFlow
    {
        private readonly ChatCallExecutor _chatCalls;
        private readonly IRelationshipScoringService _scoring;
        private readonly IPersonGetterService _persons;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<CopilotConversationalFlow> _logger;

        public CopilotConversationalFlow(
            ChatCallExecutor chatCalls,
            IRelationshipScoringService scoring,
            IPersonGetterService persons,
            ICurrentUserService currentUser,
            ILogger<CopilotConversationalFlow> logger)
        {
            _chatCalls = chatCalls;
            _scoring = scoring;
            _persons = persons;
            _currentUser = currentUser;
            _logger = logger;
        }

        public async Task HandleAsync(
            Kernel kernel,
            AgentSession session,
            AgentChatRequest request,
            AgentResponse response,
            CancellationToken cancellationToken)
        {
            // No name extraction, no regex, no pre-resolution here: the full
            // request goes to the agent turn with tools. The model resolves
            // people via QueryContacts (and spelling variants when exact
            // search finds nothing), asks for disambiguation itself, and
            // answers from tool results. A wrong guess is the model's to
            // correct on the next turn — never a dead-end string in code.
            var chat = kernel.GetRequiredService<IChatCompletionService>();
            var history = new ChatHistory(PromptRegistry.Get(PromptRegistry.CopilotSystem).Text);
            foreach (var turn in AgentHistorySanitizer.Sanitize(request.History))
            {
                if (string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase))
                    history.AddAssistantMessage(turn.Text);
                else
                    history.AddUserMessage(turn.Text);
            }
            var focus = session.PersonId == null
                ? "No person in focus."
                : $"Person in focus: {session.PersonId}. Prefer tools for this person before answering.";
            history.AddUserMessage(focus + "\nUser: " + request.Message.Trim());

            // Bound what tools return to the model, then record the full results
            // for evidence: the filter is outermost, so the recorder sees the
            // untruncated output.
            kernel.FunctionInvocationFilters.Add(new ToolResultBudgetFilter());
            var recorder = new CopilotToolCallRecorder();
            kernel.FunctionInvocationFilters.Add(recorder);

            string text;
            try
            {
                text = await _chatCalls.CompleteAsync(
                    chat,
                    history,
                    new OpenAIPromptExecutionSettings
                    {
                        FunctionChoiceBehavior = FunctionChoiceBehavior.Auto(),
                        Temperature = 0.3,
                        MaxTokens = 1200
                    },
                    kernel,
                    // Once a tool has run, a retry could repeat its side effect.
                    canRetry: () => recorder.Calls.Count == 0,
                    cancellationToken: cancellationToken,
                    breakerKey: _currentUser.UserId?.ToString());
            }
            catch (CopilotNotConfiguredException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Agent conversational call failed");
                throw CopilotErrors.FromModelFailure(ex);
            }

            // Stable answer contract: an optional JSON envelope with claims.
            // Plain text stays valid; references no tool returned are hidden.
            var grounded = CopilotEvidenceBuilder.GroundedPersonIds(recorder.Calls);
            if (session.PersonId != null)
                grounded.Add(session.PersonId.Value);
            var answer = AgentAnswerParser.Parse(text, grounded, out _);
            if (answer.Text.Length == 0)
                throw new CopilotUnavailableException("The assistant returned an empty answer.");

            response.Text += answer.Text;
            response.Answer = answer;

            // Evidence is derived from what the answer actually read, never
            // from a fixed top-of-queue snapshot: "Why?" must explain THIS
            // answer. Unknown or unparseable tool output contributes nothing.
            var evidenceBundle = CopilotEvidenceBuilder.Build(recorder.Calls, text);

            if (session.PersonId != null)
            {
                var person = await _persons.GetPersonByPersonId(session.PersonId);
                AddCitation(response, "person", session.PersonId, person?.Name ?? "contact");
                // Canonical state for the person in focus stays first so the
                // drawer always has something to show for person questions.
                var focusEvidence = await FocusEvidenceAsync(session.PersonId.Value, person?.Name ?? "contact");
                if (focusEvidence != null)
                    AddEvidence(response, focusEvidence);
                response.Actions.Add(new AgentAction { Kind = "open", Label = "Open relationship", Payload = session.PersonId.ToString() });
                response.Actions.Add(new AgentAction { Kind = "log", Label = "Log interaction", Payload = session.PersonId.ToString() });
                response.Actions.Add(new AgentAction { Kind = "explain", Label = "Explain score", Payload = session.PersonId.ToString() });
            }
            else
            {
                response.Actions.Add(new AgentAction { Kind = "open-queue", Label = "Open attention queue" });
            }

            foreach (var evidence in evidenceBundle.Evidence)
                AddEvidence(response, evidence);
            foreach (var citation in evidenceBundle.Citations)
                AddCitation(response, citation.Kind, citation.Id, citation.Label);
        }

        private async Task<AgentEvidence?> FocusEvidenceAsync(Guid personId, string name)
        {
            try
            {
                var queue = await _scoring.GetQueueAsync(200);
                var state = queue.FirstOrDefault(q => q.PersonId == personId);
                return new AgentEvidence
                {
                    Title = name,
                    Detail = state == null
                        ? "No ranked state — too little history to score."
                        : $"Band {state.Band}, urgency {Math.Round(state.UrgencyScore)}, " +
                          $"{state.InteractionCount} interactions" +
                          (state.LastContactAtUtc == null ? ", no contact recorded."
                          : $", quiet {TieDecayModel.SilenceDays(state.LastContactAtUtc, DateTime.UtcNow)}d."),
                    Kind = "derived",
                    RefId = personId,
                    RefKind = "person"
                };
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Evidence enrichment skipped for person {PersonId}", Servicess.Helpers.LogSanitizer.Sanitize(personId));
                return null;
            }
        }

        private static void AddEvidence(AgentResponse response, AgentEvidence evidence)
        {
            var exists = response.Evidence.Any(existing =>
                (existing.RefId != null && evidence.RefId != null)
                    ? existing.RefId == evidence.RefId
                      && string.Equals(existing.RefKind, evidence.RefKind, StringComparison.OrdinalIgnoreCase)
                    : existing.RefId == null && evidence.RefId == null
                      && string.Equals(existing.Title, evidence.Title, StringComparison.OrdinalIgnoreCase));
            if (!exists)
                response.Evidence.Add(evidence);
        }

        private static void AddCitation(AgentResponse response, string kind, Guid? id, string label)
        {
            var exists = response.Citations.Any(existing =>
                id != null ? existing.Id == id : string.Equals(existing.Label, label, StringComparison.OrdinalIgnoreCase));
            if (!exists)
                response.Citations.Add(new CopilotCitation { Kind = kind, Id = id, Label = label });
        }
    }
}
