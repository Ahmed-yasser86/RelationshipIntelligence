using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RelationshipIntelligence.AI;
using ServiceContracts;
using ServiceContracts.DTOs.AgentDTOs;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Cancellation must reach the agent boundary: a disconnected client stops
    /// the turn before any model or provider work starts.
    /// </summary>
    public class CopilotAgentCancellationTests
    {
        private static CopilotAgent CreateAgent(Mock<IAiProviderSettingsService> settings)
        {
            var scoring = Mock.Of<IRelationshipScoringService>();
            var interactions = Mock.Of<IInteractionService>();
            var memory = Mock.Of<IRelationshipMemoryService>();
            var events = Mock.Of<IEventService>();
            var network = Mock.Of<INetworkAnalysisService>();
            var searcher = Mock.Of<IPersonSearcherService>();
            var persons = Mock.Of<IPersonGetterService>();
            var meetings = Mock.Of<IMeetingService>();
            var digest = Mock.Of<IDigestService>();
            var preferences = Mock.Of<IRelationshipPreferenceService>();
            var copilot = Mock.Of<ICopilotService>();
            var outreach = Mock.Of<IOutreachService>();

            var currentUser = new Mock<ICurrentUserService>();
            currentUser.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
            var chatCalls = new ChatCallExecutor(NullLogger<ChatCallExecutor>.Instance);
            var peopleTools = new PeopleTools(persons, searcher, scoring);
            var scoringTools = new ScoringTools(scoring);
            var eventTools = new EventTools(events, scoring);
            var memoryTools = new MemoryTools(memory, persons);
            var meetingTools = new MeetingTools(meetings);
            var interactionTools = new InteractionTools(interactions);
            var organizationTools = new OrganizationTools();
            var outreachTools = new OutreachTools(outreach);
            var preferenceTools = new PreferenceTools(preferences);
            var digestTools = new DigestTools(digest);
            var networkTools = new NetworkTools(network);
            var reviewTools = new ReviewTools(persons, memory, meetings);
            var people = new CopilotPersonResolver(peopleTools);
            var conversation = new CopilotConversationalFlow(
                chatCalls, scoring, persons, currentUser.Object,
                NullLogger<CopilotConversationalFlow>.Instance);

            return new CopilotAgent(
                new KernelFactory(settings.Object),
                new AgentSessionStore(),
                currentUser.Object,
                peopleTools,
                scoringTools,
                eventTools,
                memoryTools,
                meetingTools,
                interactionTools,
                organizationTools,
                outreachTools,
                preferenceTools,
                digestTools,
                networkTools,
                reviewTools,
                new PlanningPlugin(meetings, outreach, copilot, memory),
                new ActionPlugin(
                    events, memory, interactions, meetings, preferences, NullLogger<ActionPlugin>.Instance, searcher),
                persons,
                outreach,
                new KeyedAsyncLock(),
                new CopilotRouter(chatCalls, currentUser.Object, NullLogger<CopilotRouter>.Instance),
                people,
                conversation,
                new CopilotOutreachFlow(outreach, copilot, people, conversation),
                new MutatingToolAuditFilter(currentUser.Object, NullLogger<MutatingToolAuditFilter>.Instance));
        }

        [Fact]
        public async Task ChatAsync_AlreadyCancelled_StopsBeforeCallingTheModel()
        {
            var settings = new Mock<IAiProviderSettingsService>();
            var agent = CreateAgent(settings);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var act = () => agent.ChatAsync(new AgentChatRequest { Message = "who needs attention?" }, cts.Token);

            await act.Should().ThrowAsync<OperationCanceledException>();
            settings.Verify(s => s.GetAsync(), Times.Never);
        }
    }
}
