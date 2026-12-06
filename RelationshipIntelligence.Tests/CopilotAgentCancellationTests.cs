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
            var query = new RelationshipQueryPlugin(
                scoring, interactions, memory, events, network, searcher, persons, meetings, digest, preferences);
            var people = new CopilotPersonResolver(query);
            var conversation = new CopilotConversationalFlow(
                chatCalls, scoring, persons, currentUser.Object,
                NullLogger<CopilotConversationalFlow>.Instance);

            return new CopilotAgent(
                new KernelFactory(settings.Object),
                new AgentSessionStore(),
                currentUser.Object,
                query,
                new PlanningPlugin(meetings, outreach, copilot, memory),
                new ActionPlugin(
                    events, memory, interactions, meetings, preferences, NullLogger<ActionPlugin>.Instance, searcher),
                persons,
                outreach,
                new KeyedAsyncLock(),
                new CopilotRouter(chatCalls, currentUser.Object, NullLogger<CopilotRouter>.Instance),
                people,
                conversation,
                new CopilotOutreachFlow(outreach, copilot, people, conversation));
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
