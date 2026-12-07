using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Tries the primary model, then the configured fallback when the primary
    /// fails. A caller cancellation is never retried on the fallback.
    /// Streaming is delegated to the primary: a stream cannot be restarted
    /// midway without duplicating content, and the app does not stream today.
    /// </summary>
    public sealed class FallbackChatCompletionService : IChatCompletionService
    {
        private readonly IChatCompletionService _primary;
        private readonly IChatCompletionService _fallback;

        public FallbackChatCompletionService(IChatCompletionService primary, IChatCompletionService fallback)
        {
            _primary = primary ?? throw new ArgumentNullException(nameof(primary));
            _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
        }

        public IReadOnlyDictionary<string, object?> Attributes => _primary.Attributes;

        public async Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
            ChatHistory chatHistory,
            PromptExecutionSettings? executionSettings = null,
            Kernel? kernel = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await _primary
                    .GetChatMessageContentsAsync(chatHistory, executionSettings, kernel, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return await _fallback
                    .GetChatMessageContentsAsync(chatHistory, executionSettings, kernel, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        public IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
            ChatHistory chatHistory,
            PromptExecutionSettings? executionSettings = null,
            Kernel? kernel = null,
            CancellationToken cancellationToken = default) =>
            _primary.GetStreamingChatMessageContentsAsync(chatHistory, executionSettings, kernel, cancellationToken);
    }
}
