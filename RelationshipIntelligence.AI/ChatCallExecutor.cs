using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Bounds one model call: a timeout per attempt, retries only for transient
    /// failures, exponential backoff, and an optional guard that vetoes retries
    /// once a tool has run (a retried turn must never repeat a side effect).
    /// </summary>
    public sealed class ChatResilienceOptions
    {
        public int MaxAttempts { get; init; } = 3;

        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(90);

        public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(500);

        public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>Injectable for deterministic tests; defaults to Task.Delay.</summary>
        public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
    }

    public sealed class ChatCallExecutor
    {
        private readonly ILogger<ChatCallExecutor> _logger;
        private readonly ChatResilienceOptions _options;

        public ChatCallExecutor(ILogger<ChatCallExecutor> logger, ChatResilienceOptions? options = null)
        {
            _logger = logger;
            _options = options ?? new ChatResilienceOptions();
        }

        /// <summary>
        /// Runs one chat completion and returns its first message content.
        /// <paramref name="canRetry"/> is evaluated at failure time: the agent
        /// passes a guard that returns false once a tool has executed.
        /// </summary>
        public async Task<string> CompleteAsync(
            IChatCompletionService chat,
            ChatHistory history,
            PromptExecutionSettings settings,
            Kernel kernel,
            Func<bool>? canRetry = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(chat);
            ArgumentNullException.ThrowIfNull(history);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(kernel);

            var maxAttempts = Math.Max(1, _options.MaxAttempts);
            for (var attempt = 1; ; attempt++)
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (_options.Timeout > TimeSpan.Zero && _options.Timeout != Timeout.InfiniteTimeSpan)
                    attemptCts.CancelAfter(_options.Timeout);

                try
                {
                    var responses = await chat
                        .GetChatMessageContentsAsync(history, settings, kernel, attemptCts.Token)
                        .ConfigureAwait(false);
                    return (responses.FirstOrDefault()?.Content ?? string.Empty).Trim();
                }
                catch (Exception ex) when (
                    attempt < maxAttempts
                    && (canRetry?.Invoke() ?? true)
                    && IsTransient(ex, cancellationToken))
                {
                    var delay = Backoff(attempt);
                    _logger.LogWarning(
                        ex,
                        "Chat call failed (attempt {Attempt}/{MaxAttempts}); retrying in {DelayMs} ms",
                        attempt,
                        maxAttempts,
                        delay.TotalMilliseconds);
                    await _options.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private TimeSpan Backoff(int attempt)
        {
            var milliseconds = _options.BaseDelay.TotalMilliseconds * Math.Pow(2, attempt - 1);
            return TimeSpan.FromMilliseconds(Math.Min(milliseconds, _options.MaxDelay.TotalMilliseconds));
        }

        private static bool IsTransient(Exception exception, CancellationToken callerToken) => exception switch
        {
            // A timeout hit only the per-attempt token; a caller cancel did not.
            OperationCanceledException => !callerToken.IsCancellationRequested,
            System.ClientModel.ClientResultException provider => provider.Status is 408 or 429 or >= 500,
            HttpRequestException => true,
            TimeoutException => true,
            System.IO.IOException => true,
            _ => false
        };
    }
}
