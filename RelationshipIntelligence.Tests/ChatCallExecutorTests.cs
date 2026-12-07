using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using RelationshipIntelligence.AI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Model calls must survive a transient provider failure, respect a timeout,
    /// and never retry an unsafe turn. Deterministic: no live model, no real delay.
    /// </summary>
    public class ChatCallExecutorTests
    {
        private readonly Kernel _kernel = Kernel.CreateBuilder().Build();
        private readonly ChatHistory _history = new("You are a test.");
        private readonly List<TimeSpan> _delays = new();

        private ChatCallExecutor Executor(int maxAttempts = 3, TimeSpan? timeout = null) =>
            new(
                NullLogger<ChatCallExecutor>.Instance,
                new ChatResilienceOptions
                {
                    MaxAttempts = maxAttempts,
                    Timeout = timeout ?? TimeSpan.FromSeconds(5),
                    BaseDelay = TimeSpan.FromMilliseconds(100),
                    Delay = (delay, _) =>
                    {
                        _delays.Add(delay);
                        return Task.CompletedTask;
                    }
                });

        private static ScriptedChat Chat() => new();

        private Task<string> CompleteAsync(ScriptedChat chat, ChatCallExecutor? executor = null, Func<bool>? canRetry = null, CancellationToken token = default) =>
            (executor ?? Executor()).CompleteAsync(
                chat,
                new ChatHistory("system"),
                new Microsoft.SemanticKernel.Connectors.OpenAI.OpenAIPromptExecutionSettings(),
                _kernel,
                canRetry,
                token);

        [Fact]
        public async Task Complete_FirstAttemptSucceeds_ReturnsTrimmedContent()
        {
            var chat = Chat().Reply("  hello  ");

            var result = await CompleteAsync(chat);

            result.Should().Be("hello");
            chat.Calls.Should().Be(1);
            _delays.Should().BeEmpty();
        }

        [Fact]
        public async Task Complete_TransientFailureThenSuccess_Retries()
        {
            var chat = Chat()
                .Fail(new HttpRequestException("connection reset"))
                .Reply("recovered");

            var result = await CompleteAsync(chat);

            result.Should().Be("recovered");
            chat.Calls.Should().Be(2);
            _delays.Should().ContainSingle();
        }

        [Fact]
        public async Task Complete_PersistentFailure_ThrowsAfterMaxAttempts()
        {
            var chat = Chat()
                .Fail(new HttpRequestException("down"))
                .Fail(new HttpRequestException("down"))
                .Fail(new HttpRequestException("down"));

            var act = () => CompleteAsync(chat, Executor(maxAttempts: 3));

            await act.Should().ThrowAsync<HttpRequestException>();
            chat.Calls.Should().Be(3);
        }

        [Fact]
        public async Task Complete_CallerCancelled_DoesNotRetry()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var chat = Chat().Fail(new OperationCanceledException(cts.Token));

            var act = () => CompleteAsync(chat, token: cts.Token);

            await act.Should().ThrowAsync<OperationCanceledException>();
            chat.Calls.Should().Be(1);
        }

        [Fact]
        public async Task Complete_Timeout_RetriesWithFreshAttempt()
        {
            var chat = Chat()
                .Delay(TimeSpan.FromMilliseconds(500))
                .Reply("second attempt");

            var result = await CompleteAsync(chat, Executor(timeout: TimeSpan.FromMilliseconds(50)));

            result.Should().Be("second attempt");
            chat.Calls.Should().Be(2);
        }

        [Fact]
        public async Task Complete_Backoff_IsExponential()
        {
            var chat = Chat()
                .Fail(new HttpRequestException("1"))
                .Fail(new HttpRequestException("2"))
                .Reply("ok");

            await CompleteAsync(chat);

            _delays.Should().Equal(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200));
        }

        [Fact]
        public async Task Complete_ToolAlreadyRan_DoesNotRetry()
        {
            var chat = Chat().Fail(new HttpRequestException("after a tool ran"));

            var act = () => CompleteAsync(chat, canRetry: () => false);

            await act.Should().ThrowAsync<HttpRequestException>();
            chat.Calls.Should().Be(1);
        }

        [Fact]
        public async Task Complete_PermanentError_IsNotRetried()
        {
            var chat = Chat().Fail(new ArgumentException("bad request shape"));

            var act = () => CompleteAsync(chat);

            await act.Should().ThrowAsync<ArgumentException>();
            chat.Calls.Should().Be(1);
        }

        [Fact]
        public async Task Complete_OpenCircuit_FailsFastWithoutCallingTheProvider()
        {
            var breaker = new ProviderCircuitBreaker(new CircuitBreakerOptions
            {
                FailureThreshold = 1,
                Clock = () => DateTimeOffset.UtcNow
            });
            breaker.RecordFailure("user-a");
            var chat = Chat().Reply("should not run");
            var executor = new ChatCallExecutor(
                NullLogger<ChatCallExecutor>.Instance,
                new ChatResilienceOptions { Delay = (_, _) => Task.CompletedTask },
                breaker);

            var act = () => executor.CompleteAsync(
                chat,
                new ChatHistory("system"),
                new Microsoft.SemanticKernel.Connectors.OpenAI.OpenAIPromptExecutionSettings(),
                _kernel,
                breakerKey: "user-a");

            await act.Should().ThrowAsync<CopilotUnavailableException>();
            chat.Calls.Should().Be(0);
        }

        [Fact]
        public async Task Complete_RecordsProviderTokenUsage()
        {
            var meter = new AiUsageMeter(new AiUsageOptions
            {
                DailyTokenLimit = 1000,
                Clock = () => DateTimeOffset.UtcNow
            });
            var chat = Chat().ReplyWithUsage("ok", 42);
            var executor = new ChatCallExecutor(
                NullLogger<ChatCallExecutor>.Instance,
                new ChatResilienceOptions { Delay = (_, _) => Task.CompletedTask },
                usageMeter: meter);

            await executor.CompleteAsync(
                chat,
                new ChatHistory("system"),
                new Microsoft.SemanticKernel.Connectors.OpenAI.OpenAIPromptExecutionSettings(),
                _kernel,
                breakerKey: "user-a");

            meter.UsedToday("user-a").Should().Be(42);
        }

        [Fact]
        public async Task Complete_ExhaustedMeter_FailsFastWithoutCallingTheProvider()
        {
            var meter = new AiUsageMeter(new AiUsageOptions
            {
                DailyTokenLimit = 10,
                Clock = () => DateTimeOffset.UtcNow
            });
            meter.Record("user-a", 10);
            var chat = Chat().Reply("should not run");
            var executor = new ChatCallExecutor(
                NullLogger<ChatCallExecutor>.Instance,
                new ChatResilienceOptions { Delay = (_, _) => Task.CompletedTask },
                usageMeter: meter);

            var act = () => executor.CompleteAsync(
                chat,
                new ChatHistory("system"),
                new Microsoft.SemanticKernel.Connectors.OpenAI.OpenAIPromptExecutionSettings(),
                _kernel,
                breakerKey: "user-a");

            await act.Should().ThrowAsync<CopilotUnavailableException>();
            chat.Calls.Should().Be(0);
        }

        private sealed class ScriptedChat : IChatCompletionService
        {
            private readonly Queue<Func<CancellationToken, Task<IReadOnlyList<ChatMessageContent>>>> _steps = new();

            public int Calls { get; private set; }

            public IReadOnlyDictionary<string, object?> Attributes { get; } = new Dictionary<string, object?>();

            public ScriptedChat Reply(string content) => Then(_ => Task.FromResult<IReadOnlyList<ChatMessageContent>>(
                new[] { new ChatMessageContent(AuthorRole.Assistant, content) }));

            public ScriptedChat ReplyWithUsage(string content, long tokens) => Then(_ =>
                Task.FromResult<IReadOnlyList<ChatMessageContent>>(new[]
                {
                    new ChatMessageContent(
                        AuthorRole.Assistant,
                        content,
                        metadata: new Dictionary<string, object?>
                        {
                            ["Usage"] = new Microsoft.Extensions.AI.UsageDetails { TotalTokenCount = tokens }
                        })
                }));

            public ScriptedChat Fail(Exception exception) => Then(_ => Task.FromException<IReadOnlyList<ChatMessageContent>>(exception));

            public ScriptedChat Delay(TimeSpan delay) => Then(async token =>
            {
                await Task.Delay(delay, token);
                return new[] { new ChatMessageContent(AuthorRole.Assistant, "late") };
            });

            private ScriptedChat Then(Func<CancellationToken, Task<IReadOnlyList<ChatMessageContent>>> step)
            {
                _steps.Enqueue(step);
                return this;
            }

            public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
                ChatHistory chatHistory,
                PromptExecutionSettings? executionSettings = null,
                Kernel? kernel = null,
                CancellationToken cancellationToken = default)
            {
                Calls++;
                if (_steps.Count == 0)
                    throw new InvalidOperationException("No scripted step left.");
                return _steps.Dequeue()(cancellationToken);
            }

            public IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
                ChatHistory chatHistory,
                PromptExecutionSettings? executionSettings = null,
                Kernel? kernel = null,
                CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }
}
