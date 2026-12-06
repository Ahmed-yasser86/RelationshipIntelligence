using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Moq;
using RelationshipIntelligence.AI;
using ServiceContracts;
using ServiceContracts.DTOs;
using ServiceContracts.DTOs.AgentDTOs;
using ServiceContracts.DTOs.OrganizationDTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Golden conversations: the real CopilotAgent, real plugins, and a
    /// scripted chat service. No live model, no database. Locks the wiring
    /// that unit tests of the pieces cannot see.
    /// </summary>
    public class CopilotAgentGoldenConversationTests
    {
        private const string AnswerRoute =
            """{"goal":"answer","personRefs":[],"isExplicitInstruction":false,"needsClarification":false}""";

        private readonly Mock<IRelationshipScoringService> _scoring = new();
        private readonly Mock<IPersonGetterService> _persons = new();
        private readonly Mock<IOrganizationService> _organizations = new();
        private readonly Mock<ICurrentUserService> _currentUser = new();
        private readonly ScriptedChat _chat = new();

        public CopilotAgentGoldenConversationTests()
        {
            _currentUser.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
            _persons.Setup(p => p.GetAllPersons()).ReturnsAsync(new List<PersonRespones>());
        }

        private CopilotAgent CreateAgent()
        {
            var interactions = Mock.Of<IInteractionService>();
            var memory = Mock.Of<IRelationshipMemoryService>();
            var events = Mock.Of<IEventService>();
            var network = Mock.Of<INetworkAnalysisService>();
            var searcher = Mock.Of<IPersonSearcherService>();
            var meetings = Mock.Of<IMeetingService>();
            var digest = Mock.Of<IDigestService>();
            var preferences = Mock.Of<IRelationshipPreferenceService>();
            var copilot = Mock.Of<ICopilotService>();
            var outreach = Mock.Of<IOutreachService>();
            var chatCalls = new ChatCallExecutor(NullLogger<ChatCallExecutor>.Instance);
            var peopleTools = new PeopleTools(_persons.Object, searcher, _scoring.Object);
            var scoringTools = new ScoringTools(_scoring.Object);
            var eventTools = new EventTools(events, _scoring.Object);
            var memoryTools = new MemoryTools(memory, _persons.Object);
            var meetingTools = new MeetingTools(meetings);
            var interactionTools = new InteractionTools(interactions);
            var organizationTools = new OrganizationTools(_organizations.Object);
            var outreachTools = new OutreachTools(outreach);
            var preferenceTools = new PreferenceTools(preferences);
            var digestTools = new DigestTools(digest);
            var networkTools = new NetworkTools(network);
            var reviewTools = new ReviewTools(_persons.Object, memory, meetings);
            var people = new CopilotPersonResolver(peopleTools);
            var conversation = new CopilotConversationalFlow(
                chatCalls, _scoring.Object, _persons.Object, _currentUser.Object,
                NullLogger<CopilotConversationalFlow>.Instance);

            return new CopilotAgent(
                new ScriptedKernelFactory(_chat),
                new AgentSessionStore(),
                _currentUser.Object,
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
                    events, memory, interactions, meetings, preferences,
                    NullLogger<ActionPlugin>.Instance, searcher),
                _persons.Object,
                outreach,
                new KeyedAsyncLock(),
                new CopilotRouter(chatCalls, _currentUser.Object, NullLogger<CopilotRouter>.Instance),
                people,
                conversation,
                new CopilotOutreachFlow(outreach, copilot, people, conversation),
                new MutatingToolAuditFilter(_currentUser.Object, NullLogger<MutatingToolAuditFilter>.Instance));
        }

        [Fact]
        public async Task AttentionQuestion_EvidenceAndCitationsComeFromTheQueueTool()
        {
            var mohamed = Guid.NewGuid();
            var tarek = Guid.NewGuid();
            _scoring.Setup(s => s.GetQueueAsync(It.IsAny<int>())).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = mohamed, Name = "Mohamed Farouk", Band = "Drifting",
                    UrgencyScore = 90, InteractionCount = 3, SilenceDays = 121, EvidenceStatus = "Established"
                },
                new()
                {
                    PersonId = tarek, Name = "Tarek Mansour", Band = "Drifting",
                    UrgencyScore = 86, InteractionCount = 1, SilenceDays = 28, EvidenceStatus = "EarlyEstimate"
                }
            });
            _chat
                .Text(AnswerRoute)
                .ToolThenText(
                    "scoring",
                    "GetAttentionItemsAsync",
                    new KernelArguments { ["top"] = 10 },
                    "Mohamed Farouk needs attention first.");

            var response = await CreateAgent().ChatAsync(new AgentChatRequest { Message = "who needs attention?" });

            response.Evidence.Select(e => e.Title).Should().Equal("Mohamed Farouk", "Tarek Mansour");
            response.Citations.Select(c => c.Id).Should().BeEquivalentTo(new Guid?[] { mohamed, tarek });
            response.PromptVersion.Should().Be(CopilotPrompts.Version);
        }

        [Fact]
        public async Task AttentionQuestion_StructuredAnswer_KeepsOnlyGroundedClaims()
        {
            var mohamed = Guid.NewGuid();
            var fabricated = Guid.NewGuid();
            _scoring.Setup(s => s.GetQueueAsync(It.IsAny<int>())).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = mohamed, Name = "Mohamed Farouk", Band = "Drifting",
                    UrgencyScore = 90, InteractionCount = 3, SilenceDays = 121, EvidenceStatus = "Established"
                }
            });
            var structured = JsonSerializer.Serialize(new
            {
                answer = "Mohamed Farouk needs attention.",
                claims = new object[]
                {
                    new { text = "Quiet for 121 days.", personIds = new[] { mohamed } },
                    new { text = "Invented claim.", personIds = new[] { fabricated } }
                },
                followUp = "Want a check-in draft?"
            });
            _chat
                .Text(AnswerRoute)
                .ToolThenText(
                    "scoring",
                    "GetAttentionItemsAsync",
                    new KernelArguments { ["top"] = 10 },
                    structured);

            var response = await CreateAgent().ChatAsync(new AgentChatRequest { Message = "who needs attention?" });

            response.Text.Should().Be("Mohamed Farouk needs attention.");
            response.Answer.Text.Should().Be(response.Text);
            response.Answer.Kind.Should().Be("answer");
            response.Answer.Claims.Should().ContainSingle().Which.Text.Should().Be("Quiet for 121 days.");
            response.Answer.Claims[0].PersonIds.Should().Equal(mohamed);
            response.Answer.FollowUp.Should().Be("Want a check-in draft?");
            response.Answer.Limitations.Should().NotBeEmpty();
        }

        [Fact]
        public async Task OrganizationQuestion_EvidenceFollowsTheAnswer_NotTheAttentionQueue()
        {
            _organizations.Setup(o => o.GetAllAsync()).ReturnsAsync(new List<OrganizationResponse>
            {
                new() { CircleId = Guid.NewGuid(), Name = "Ex: NilePay", MemberCount = 2 },
                new() { CircleId = Guid.NewGuid(), Name = "Proceedit", MemberCount = 16 }
            });
            _scoring.Setup(s => s.GetQueueAsync(It.IsAny<int>())).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new() { PersonId = Guid.NewGuid(), Name = "Unrelated Person", Band = "AtRisk", UrgencyScore = 99 }
            });
            _chat
                .Text(AnswerRoute)
                .ToolThenText(
                    "organizations",
                    "ListOrganizationsAsync",
                    new KernelArguments(),
                    "Proceedit has the most people, with 16 contacts.");

            var response = await CreateAgent().ChatAsync(new AgentChatRequest { Message = "which organization has the most people?" });

            _chat.LastToolResult.Should().Contain("Proceedit");
            response.Evidence.Select(e => e.Title).Should().ContainInOrder("Proceedit", "Ex: NilePay");
            response.Evidence.Should().NotContain(e => e.Title == "Unrelated Person");
        }

        [Fact]
        public async Task PersonFocus_AlwaysHasCanonicalStateEvidence()
        {
            var personId = Guid.NewGuid();
            _persons.Setup(p => p.GetPersonByPersonId(personId))
                .ReturnsAsync(new PersonRespones { PersonId = personId, Name = "Salma El-Sayed" });
            _scoring.Setup(s => s.GetQueueAsync(It.IsAny<int>())).ReturnsAsync(new List<RelationshipHealthResponse>
            {
                new()
                {
                    PersonId = personId, Name = "Salma El-Sayed", Band = "AtRisk",
                    UrgencyScore = 80, InteractionCount = 4, SilenceDays = 84, EvidenceStatus = "Established"
                }
            });
            _chat.Text(AnswerRoute).Text("Salma is at risk; reach out this week.");

            var response = await CreateAgent().ChatAsync(new AgentChatRequest
            {
                Message = "what about Salma?",
                AppContext = new AgentAppContext { PersonId = personId }
            });

            response.Evidence.Should().ContainSingle();
            response.Evidence[0].Title.Should().Be("Salma El-Sayed");
            response.Evidence[0].RefId.Should().Be(personId);
        }

        [Fact]
        public async Task AnswerWithoutTools_HasNoEvidence_AndNeverReadsTheQueue()
        {
            _chat.Text(AnswerRoute).Text("Proceedit is your biggest organization.");

            var response = await CreateAgent().ChatAsync(new AgentChatRequest { Message = "biggest org?" });

            response.Evidence.Should().BeEmpty();
            _scoring.Verify(s => s.GetQueueAsync(It.IsAny<int>()), Times.Never);
        }

        private sealed class ScriptedKernelFactory : IKernelFactory
        {
            private readonly ScriptedChat _chat;

            public ScriptedKernelFactory(ScriptedChat chat) => _chat = chat;

            public Task<Kernel> CreateAsync(RelationshipPlugin? plugin = null)
            {
                var builder = Kernel.CreateBuilder();
                builder.Services.AddSingleton<IChatCompletionService>(_chat);
                var kernel = builder.Build();
                _chat.Kernel = kernel;
                if (plugin != null)
                    kernel.Plugins.AddFromObject(plugin, "relationships");
                return Task.FromResult(kernel);
            }
        }

        private sealed class ScriptedChat : IChatCompletionService
        {
            private readonly Queue<Func<Kernel, Task<IReadOnlyList<ChatMessageContent>>>> _steps = new();

            public Kernel? Kernel { get; set; }

            public string? LastToolResult { get; private set; }

            public IReadOnlyDictionary<string, object?> Attributes { get; } = new Dictionary<string, object?>();

            public ScriptedChat Text(string text)
            {
                _steps.Enqueue(_ => Task.FromResult<IReadOnlyList<ChatMessageContent>>(
                    new[] { new ChatMessageContent(AuthorRole.Assistant, text) }));
                return this;
            }

            public ScriptedChat ToolThenText(string plugin, string function, KernelArguments arguments, string answer)
            {
                _steps.Enqueue(async kernel =>
                {
                    var functions = kernel.Plugins[plugin];
                    var target = functions.FirstOrDefault(f => string.Equals(f.Name, function, StringComparison.OrdinalIgnoreCase))
                        ?? functions.FirstOrDefault(f => f.Name.StartsWith(function.Replace("Async", string.Empty), StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidOperationException(
                            $"No function '{function}' in '{plugin}'. Available: {string.Join(", ", functions.Select(f => f.Name))}");
                    LastToolResult = (await kernel.InvokeAsync(target, arguments)).ToString();
                    return new[] { new ChatMessageContent(AuthorRole.Assistant, answer) };
                });
                return this;
            }

            public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
                ChatHistory chatHistory,
                PromptExecutionSettings? executionSettings = null,
                Kernel? kernel = null,
                CancellationToken cancellationToken = default)
            {
                if (_steps.Count == 0)
                    throw new InvalidOperationException("No scripted chat step left.");
                return _steps.Dequeue()(kernel ?? Kernel
                    ?? throw new InvalidOperationException("No kernel available to the scripted chat."));
            }

            public IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
                ChatHistory chatHistory,
                PromptExecutionSettings? executionSettings = null,
                Kernel? kernel = null,
                CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }
}
