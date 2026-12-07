using FluentAssertions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Moq;
using RelationshipIntelligence.AI;
using ServiceContracts;
using ServiceContracts.DTOs.CopilotDTOs;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// A5: when the primary model fails, one configured fallback model answers.
    /// The fallback is optional and must never change behavior when unset.
    /// </summary>
    public class FallbackChatCompletionTests
    {
        private static ChatHistory History() => new("system");

        [Fact]
        public async Task PrimarySucceeds_FallbackIsNotCalled()
        {
            var primary = new ScriptedChat("primary");
            var fallback = new ScriptedChat("fallback");

            var result = await new FallbackChatCompletionService(primary, fallback)
                .GetChatMessageContentsAsync(History());

            result[0].Content.Should().Be("primary");
            fallback.Calls.Should().Be(0);
        }

        [Fact]
        public async Task PrimaryFails_FallbackAnswers()
        {
            var primary = new ScriptedChat(new HttpRequestException("down"));
            var fallback = new ScriptedChat("fallback");

            var result = await new FallbackChatCompletionService(primary, fallback)
                .GetChatMessageContentsAsync(History());

            result[0].Content.Should().Be("fallback");
            primary.Calls.Should().Be(1);
            fallback.Calls.Should().Be(1);
        }

        [Fact]
        public async Task BothFail_ThrowsTheFallbackError()
        {
            var service = new FallbackChatCompletionService(
                new ScriptedChat(new HttpRequestException("primary")),
                new ScriptedChat(new InvalidOperationException("fallback")));

            var act = () => service.GetChatMessageContentsAsync(History());

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("fallback");
        }

        [Fact]
        public async Task CallerCancelled_DoesNotFallBack()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var primary = new ScriptedChat(new OperationCanceledException(cts.Token));
            var fallback = new ScriptedChat("fallback");

            var act = () => new FallbackChatCompletionService(primary, fallback)
                .GetChatMessageContentsAsync(History(), cancellationToken: cts.Token);

            await act.Should().ThrowAsync<OperationCanceledException>();
            fallback.Calls.Should().Be(0);
        }

        [Fact]
        public void Attributes_ComeFromThePrimary()
        {
            var primary = new ScriptedChat("p");
            primary.Metadata["model"] = "primary-model";

            new FallbackChatCompletionService(primary, new ScriptedChat("f"))
                .Attributes["model"].Should().Be("primary-model");
        }

        [Fact]
        public async Task KernelFactory_NoFallbackModel_RegistersThePlainService()
        {
            var kernel = await Factory(null).CreateAsync();

            kernel.GetRequiredService<IChatCompletionService>().Should().BeOfType<OpenAIChatCompletionService>();
        }

        [Fact]
        public async Task KernelFactory_WithFallbackModel_WrapsInFallback()
        {
            var kernel = await Factory("fallback-model").CreateAsync();

            kernel.GetRequiredService<IChatCompletionService>().Should().BeOfType<FallbackChatCompletionService>();
        }

        [Fact]
        public async Task KernelFactory_FallbackEqualPrimary_RegistersThePlainService()
        {
            var kernel = await Factory("primary-model").CreateAsync();

            kernel.GetRequiredService<IChatCompletionService>().Should().BeOfType<OpenAIChatCompletionService>();
        }

        private static KernelFactory Factory(string? fallback)
        {
            var settings = new Mock<IAiProviderSettingsService>();
            settings.Setup(s => s.GetAsync())
                .ReturnsAsync(new AiProviderSettingsResponse { Model = "primary-model", BaseUrl = "https://api.example.com/v1" });
            settings.Setup(s => s.GetUnprotectedKeyAsync()).ReturnsAsync("test-key");
            return new KernelFactory(settings.Object, fallback);
        }

        private sealed class ScriptedChat : IChatCompletionService
        {
            private readonly Func<Task<IReadOnlyList<ChatMessageContent>>> _reply;

            public ScriptedChat(string reply) : this(() =>
                Task.FromResult<IReadOnlyList<ChatMessageContent>>(
                    new[] { new ChatMessageContent(AuthorRole.Assistant, reply) }))
            {
            }

            public ScriptedChat(Exception error) : this(() =>
                Task.FromException<IReadOnlyList<ChatMessageContent>>(error))
            {
            }

            private ScriptedChat(Func<Task<IReadOnlyList<ChatMessageContent>>> reply) => _reply = reply;

            public int Calls { get; private set; }

            public Dictionary<string, object?> Metadata { get; } = new();

            public IReadOnlyDictionary<string, object?> Attributes => Metadata;

            public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
                ChatHistory chatHistory,
                PromptExecutionSettings? executionSettings = null,
                Kernel? kernel = null,
                CancellationToken cancellationToken = default)
            {
                Calls++;
                return _reply();
            }

            public IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
                ChatHistory chatHistory,
                PromptExecutionSettings? executionSettings = null,
                Kernel? kernel = null,
                CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }
}
