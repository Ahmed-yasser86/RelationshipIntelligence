using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using ServiceContracts;
using ServiceContracts.DTOs.AgentDTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Orchestrates one co-pilot turn: session ownership and locking, kernel
    /// composition, routing, and the final working state. Each lane lives in
    /// its own collaborator.
    /// </summary>
    public sealed class CopilotAgent : ICopilotAgent
    {
        private readonly IKernelFactory _kernels;
        private readonly IAgentSessionStore _sessions;
        private readonly ICurrentUserService _currentUser;
        private readonly PeopleTools _peopleTools;
        private readonly ScoringTools _scoringTools;
        private readonly EventTools _eventTools;
        private readonly MemoryTools _memoryTools;
        private readonly MeetingTools _meetingTools;
        private readonly InteractionTools _interactionTools;
        private readonly OrganizationTools _organizationTools;
        private readonly OutreachTools _outreachTools;
        private readonly PreferenceTools _preferenceTools;
        private readonly DigestTools _digestTools;
        private readonly NetworkTools _networkTools;
        private readonly ReviewTools _reviewTools;
        private readonly PlanningPlugin _planning;
        private readonly ActionPlugin _actions;
        private readonly IPersonGetterService _persons;
        private readonly IOutreachService _outreach;
        private readonly KeyedAsyncLock _sessionLocks;
        private readonly CopilotRouter _router;
        private readonly CopilotPersonResolver _people;
        private readonly CopilotConversationalFlow _conversation;
        private readonly CopilotOutreachFlow _outreachFlow;
        private readonly MutatingToolAuditFilter _mutationAudit;

        public CopilotAgent(
            IKernelFactory kernels,
            IAgentSessionStore sessions,
            ICurrentUserService currentUser,
            PeopleTools peopleTools,
            ScoringTools scoringTools,
            EventTools eventTools,
            MemoryTools memoryTools,
            MeetingTools meetingTools,
            InteractionTools interactionTools,
            OrganizationTools organizationTools,
            OutreachTools outreachTools,
            PreferenceTools preferenceTools,
            DigestTools digestTools,
            NetworkTools networkTools,
            ReviewTools reviewTools,
            PlanningPlugin planning,
            ActionPlugin actions,
            IPersonGetterService persons,
            IOutreachService outreach,
            KeyedAsyncLock sessionLocks,
            CopilotRouter router,
            CopilotPersonResolver people,
            CopilotConversationalFlow conversation,
            CopilotOutreachFlow outreachFlow,
            MutatingToolAuditFilter mutationAudit)
        {
            _kernels = kernels;
            _sessions = sessions;
            _currentUser = currentUser;
            _peopleTools = peopleTools;
            _scoringTools = scoringTools;
            _eventTools = eventTools;
            _memoryTools = memoryTools;
            _meetingTools = meetingTools;
            _interactionTools = interactionTools;
            _organizationTools = organizationTools;
            _outreachTools = outreachTools;
            _preferenceTools = preferenceTools;
            _digestTools = digestTools;
            _networkTools = networkTools;
            _reviewTools = reviewTools;
            _planning = planning;
            _actions = actions;
            _persons = persons;
            _outreach = outreach;
            _sessionLocks = sessionLocks;
            _router = router;
            _people = people;
            _conversation = conversation;
            _outreachFlow = outreachFlow;
            _mutationAudit = mutationAudit;
        }

        private Guid OwnerId()
        {
            var id = _currentUser.UserId;
            if (id == null || id == Guid.Empty)
                throw new UnauthorizedAccessException("The co-pilot requires an authenticated user.");
            return id.Value;
        }

        public async Task<AgentResponse> ChatAsync(AgentChatRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Message))
                throw new ArgumentException("Message is required.", nameof(request));

            // Stop before touching session state, the model, or any provider
            // setting when the client has already gone away.
            cancellationToken.ThrowIfCancellationRequested();

            var ownerId = OwnerId();
            var session = await _sessions.GetOrCreateAsync(request.SessionId, ownerId);
            // One message at a time per session: load → handle → save must not
            // interleave with another request for the same conversation.
            using var sessionLock = await _sessionLocks.AcquireAsync(
                $"{ownerId:N}:{session.SessionId:N}", cancellationToken);
            AdoptAppContext(session, request.AppContext);

            // A just-made disambiguation pick sets the focus; the agent turn
            // below then answers with the focus already resolved.
            var adoptedChoice = AdoptPendingChoice(session, request.Message.Trim());

            var kernel = await _kernels.CreateAsync();
            kernel.Plugins.AddFromObject(_peopleTools, "people");
            kernel.Plugins.AddFromObject(_scoringTools, "scoring");
            kernel.Plugins.AddFromObject(_eventTools, "events");
            kernel.Plugins.AddFromObject(_memoryTools, "memory");
            kernel.Plugins.AddFromObject(_meetingTools, "meetings");
            kernel.Plugins.AddFromObject(_interactionTools, "interactions");
            kernel.Plugins.AddFromObject(_organizationTools, "organizations");
            kernel.Plugins.AddFromObject(_outreachTools, "outreach");
            kernel.Plugins.AddFromObject(_preferenceTools, "preferences");
            kernel.Plugins.AddFromObject(_digestTools, "digest");
            kernel.Plugins.AddFromObject(_networkTools, "network");
            kernel.Plugins.AddFromObject(_reviewTools, "review");
            kernel.Plugins.AddFromObject(_planning, "planning");
            kernel.Plugins.AddFromObject(_actions, "actions");
            kernel.FunctionInvocationFilters.Add(_mutationAudit);

            // One LLM call routes; a second LLM call (with tools) answers.
            // No keyword/regex routing anywhere in the chat path: every
            // capability the chat offers is an agent tool, and the model
            // picks the tool — including mention resolution below.
            var goal = await _router.ClassifyAsync(kernel, session, request, cancellationToken);
            // A focus from an earlier turn must not leak into a new topic:
            // the router says whether this message still refers to that
            // person. An explicit pick or app context for THIS message wins.
            var explicitFocus = adoptedChoice || request.AppContext?.PersonId != null;
            if (!explicitFocus && session.PersonId != null && !goal.KeepFocus)
                session.PersonId = null;
            var response = new AgentResponse
            {
                SessionId = session.SessionId,
                PromptVersion = CopilotPrompts.Version
            };

            switch (goal.Goal)
            {
                case "greet":
                    response.Text += "Hi — I keep track of your relationships with you. Ask what is happening with someone, who needs attention, what is coming up, or tell me to prepare messages, a call brief, or a meeting.";
                    response.Actions.Add(new AgentAction { Kind = "ask", Label = "Who needs attention?" });
                    break;
                case "meeting":
                    await HandleMeetingAsync(kernel, session, request, goal, response, cancellationToken);
                    break;
                case "outreach":
                    await _outreachFlow.HandleAsync(kernel, session, request, response, cancellationToken);
                    break;
                case "act":
                    await HandleActionAsync(kernel, session, request, goal, response, cancellationToken);
                    break;
                default:
                    await _conversation.HandleAsync(kernel, session, request, response, cancellationToken);
                    break;
            }

            await _sessions.SaveAsync(ownerId, session);
            response.WorkingState = await WorkingStateAsync(session);
            FinalizeAnswer(response);
            return response;
        }

        /// <summary>
        /// Completes the structured-answer contract for every lane: the text
        /// the user sees is the answer, and the kind reflects what the turn
        /// produced. Claims, follow-up, and limitations come from the parser.
        /// </summary>
        private static void FinalizeAnswer(AgentResponse response)
        {
            response.Answer.Text = response.Text;
            response.Answer.Kind = response.NeedsInput != null
                ? "clarification"
                : response.Actions.Any(a => a.Kind is "log" or "prepare-meeting" or "approve-batch")
                    ? "action"
                    : "answer";
        }

        private static void AdoptAppContext(AgentSession session, AgentAppContext context)
        {
            if (context == null) return;
            if (context.PersonId != null && session.PersonId == null)
                session.PersonId = context.PersonId;
            else if (context.PersonId != null && session.PersonId != context.PersonId && session.CurrentTask == null)
                session.PersonId = context.PersonId;
            if (context.SelectedPersonIds.Length > 0 && session.SelectedPersonIds.Count == 0)
                session.SelectedPersonIds.AddRange(context.SelectedPersonIds.Where(id => !session.SelectedPersonIds.Contains(id)));
            if (context.MeetingId != null && session.MeetingId == null)
                session.MeetingId = context.MeetingId;
            if (context.BatchId != null && session.BatchId == null)
                session.BatchId = context.BatchId;
        }

        /// <summary>
        /// Applies a pending disambiguation pick. On a match the focus is set
        /// and routing continues with the focus already resolved, so the name
        /// inside the label is never re-extracted into a second prompt.
        /// Anything else clears the pending pick — a new question is never
        /// trapped behind an old clarification.
        /// </summary>
        private static bool AdoptPendingChoice(AgentSession session, string message)
        {
            if (session.PendingCandidates.Count == 0)
                return false;
            var picked = PersonChoiceLabels.MatchChoice(
                session.PendingCandidates.Select(c => (c.PersonId, c.Label)).ToList(), message);
            session.PendingCandidates.Clear();
            if (picked == null)
                return false;
            session.PersonId = picked.Value;
            session.CurrentTask = null;
            return true;
        }

        private async Task HandleActionAsync(Kernel kernel, AgentSession session, AgentChatRequest request, GoalClassification goal, AgentResponse response, CancellationToken cancellationToken)
        {
            if (!goal.IsExplicitInstruction)
            {
                response.Text += "Before I do that, confirm exactly what you want — for example \"log a call with Salma about the proposal\". Nothing changes until you say so.";
                response.NeedsInput = new AgentClarification
                {
                    Prompt = "What exactly should I do?",
                    Options = new List<string>()
                };
                return;
            }

            if (session.PersonId == null && goal.PersonRefs.Count > 0)
            {
                var candidates = await _people.ResolveCandidatesAsync(goal.PersonRefs[0]);
                if (candidates.Count == 1)
                    session.PersonId = candidates[0].Id;
                // Zero or several: do NOT answer "I don't have" or "which
                // one" here — the agent turn below resolves via QueryContacts
                // (with spelling variants) and asks itself when ambiguous.
            }

            var person = session.PersonId == null
                ? null
                : await _persons.GetPersonByPersonId(session.PersonId);
            var name = person?.Name ?? "contact";
            // No keyword parsing: hand the full request to the agent turn
            // with tools. The model resolves the person via QueryContacts,
            // proposes the concrete mutation, and executes only the
            // confirmation-gated action tools.
            await _conversation.HandleAsync(kernel, session, request, response, cancellationToken);
            if (session.PersonId != null)
                response.Actions.Add(new AgentAction { Kind = "log", Label = $"Log interaction with {name}", Payload = session.PersonId.ToString() });
        }

        private async Task HandleMeetingAsync(Kernel kernel, AgentSession session, AgentChatRequest request, GoalClassification goal, AgentResponse response, CancellationToken cancellationToken)
        {
            if (session.MeetingId == null)
            {
                if (goal.PersonRefs.Count == 0)
                {
                    response.Text += "Who is the call or meeting with? Give me a name and I'll map it to your contacts.";
                    response.NeedsInput = new AgentClarification { Prompt = "Who is the call or meeting with?", Options = new List<string>() };
                    session.CurrentTask = "meeting-prep";
                    return;
                }

                // Resolve each named participant via the same QueryContacts
                // path the agent uses (exact + spelling variants inside the
                // tool chain). Only the unambiguous single-match fast path
                // stays here; zero/multi matches defer to the agent turn,
                // which disambiguates with evidence instead of dead-ending.
                var mapped = new List<Guid>();
                foreach (var name in goal.PersonRefs.Distinct(StringComparer.OrdinalIgnoreCase).Take(10))
                {
                    var candidates = await _people.ResolveCandidatesAsync(name);
                    if (candidates.Count != 1)
                    {
                        await _conversation.HandleAsync(kernel, session, request, response, cancellationToken);
                        return;
                    }
                    mapped.Add(candidates[0].Id);
                }

                session.CurrentTask = "meeting-prep";
                session.SelectedPersonIds.Clear();
                session.SelectedPersonIds.AddRange(mapped);
                if (mapped.Count == 1)
                    session.PersonId = mapped[0];

                // The agent turn decides what the user actually wants: a call
                // brief (planning.PrepareCallBriefAsync), a meeting draft, or
                // a log. Never force a title/date the user did not ask for.
                await _conversation.HandleAsync(kernel, session, request, response, cancellationToken);
                return;
            }

            await _conversation.HandleAsync(kernel, session, request, response, cancellationToken);
        }

        private async Task<AgentWorkingState> WorkingStateAsync(AgentSession session)
        {
            var state = new AgentWorkingState
            {
                CurrentTask = session.CurrentTask,
                Channel = session.Channel,
                Intent = session.Intent,
                PendingApprovals = session.PendingApprovals.ToList()
            };

            var names = new Dictionary<Guid, string?>();
            if (session.SelectedPersonIds.Count > 0 || session.PersonId != null)
            {
                var people = await _persons.GetAllPersons();
                foreach (var person in people.Where(p => p != null))
                    names[person!.PersonId] = person.Name;
            }
            if (session.PersonId != null && names.TryGetValue(session.PersonId.Value, out var single))
                state.SelectedPeople.Add(single ?? "contact");
            foreach (var id in session.SelectedPersonIds)
                state.SelectedPeople.Add(names.TryGetValue(id, out var name) ? name ?? "contact" : "contact");

            if (session.BatchId != null)
            {
                try
                {
                    var batch = await _outreach.GetAsync(session.BatchId.Value);
                    state.Intent = batch.Intent;
                    state.Channel = batch.Channel.ToString();
                }
                catch (KeyNotFoundException) { }
            }
            return state;
        }
    }
}
