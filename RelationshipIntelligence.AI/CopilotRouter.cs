using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using ServiceContracts;
using ServiceContracts.DTOs.AgentDTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    public sealed class GoalClassification
    {
        public string Goal { get; set; } = "unknown";
        public List<string> PersonRefs { get; set; } = new();
        public bool IsExplicitInstruction { get; set; }
        public bool NeedsClarification { get; set; }
        public string? ClarificationPrompt { get; set; }
        /// <summary>
        /// True only when the message refers to the person currently in focus
        /// (name, pronoun, or the same person's topic). False starts a new
        /// topic, so stale focus must not leak into the next answer.
        /// </summary>
        public bool KeepFocus { get; set; } = true;
    }

    /// <summary>
    /// One model call that routes a request to a lane. No keyword or regex
    /// routing: the model classifies, and a parse failure degrades to the
    /// conversational lane instead of guessing.
    /// </summary>
    public sealed class CopilotRouter
    {
        private const string GoalPrompt = """
            Route the user's relationship-assistant request to exactly one lane. Respond with EXACTLY this JSON and nothing else:
            {"goal":"greet|answer|act|meeting|outreach|unknown",
             "personRefs":["names mentioned"],
             "isExplicitInstruction":true|false,
             "needsClarification":true|false,
             "clarificationPrompt":"..."|null,
             "keepFocus":true|false}
            Lanes (pick one):
            - greet: hellos, capability questions, small talk.
            - answer: any question answered by reading data (who/what/when/why about contacts, orgs, interactions, events, meetings, outreach, memories, queue, digest, reminders, preferences). DEFAULT for questions.
            - act: the message itself orders ONE concrete mutation ("log a call with Salma", "remind me about X every 10 days", "create ..."). isExplicitInstruction true ONLY here.
            - meeting: plan/log/process a meeting (participants, agenda, transcript, brief).
            - outreach: build a contact batch, drafts, approve drafts, channel choice.
            keepFocus: true ONLY when the message refers to the person currently in focus (their name, a pronoun such as she/he/they/her/him, or clearly continues that person's topic). false when it starts a new topic, asks about the network in general, or names someone else. Irrelevant when no person is in focus.
            Rules: needsClarification true only when required information is missing (action on nobody, meeting with nobody). Never invent names: personRefs contains ONLY names literally present in the message.
            """;

        private readonly ChatCallExecutor _chatCalls;
        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<CopilotRouter> _logger;

        public CopilotRouter(
            ChatCallExecutor chatCalls,
            ICurrentUserService currentUser,
            ILogger<CopilotRouter> logger)
        {
            _chatCalls = chatCalls;
            _currentUser = currentUser;
            _logger = logger;
        }

        public async Task<GoalClassification> ClassifyAsync(
            Kernel kernel,
            AgentSession session,
            AgentChatRequest request,
            CancellationToken cancellationToken)
        {
            var chat = kernel.GetRequiredService<IChatCompletionService>();
            var history = new ChatHistory(GoalPrompt);
            history.AddUserMessage(
                $"Current task: {session.CurrentTask ?? "none"}. " +
                $"Known person in focus: {(session.PersonId == null ? "none" : session.PersonId.ToString())}. " +
                $"Recent turns: {string.Join(" | ", AgentHistorySanitizer.Sanitize(request.History).TakeLast(4).Select(t => $"{t.Role}: {t.Text}"))}\n" +
                $"Message: {request.Message.Trim()}");
            try
            {
                var content = await _chatCalls.CompleteAsync(
                    chat,
                    history,
                    new OpenAIPromptExecutionSettings
                    {
                        Temperature = 0,
                        MaxTokens = 400
                    },
                    kernel,
                    cancellationToken: cancellationToken,
                    breakerKey: _currentUser.UserId?.ToString());
                var json = ExtractJson(content);
                var parsed = JsonSerializer.Deserialize<GoalClassification>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed != null && !string.IsNullOrWhiteSpace(parsed.Goal))
                    return parsed;
            }
            catch (CopilotNotConfiguredException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Goal classification fell back to conversational handling");
            }
            return new GoalClassification { Goal = "unknown" };
        }

        private static string ExtractJson(string content)
        {
            var start = content.IndexOf('{');
            var end = content.LastIndexOf('}');
            if (start < 0 || end <= start)
                throw new CopilotUnavailableException("The assistant returned an unparseable classification.");
            return content.Substring(start, end - start + 1);
        }
    }
}
