using System;

namespace RelationshipIntelligence.AI
{
    public sealed class CopilotUnavailableException : InvalidOperationException
    {
        public CopilotUnavailableException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }

    public static class CopilotErrors
    {
        /// <summary>
        /// Turns a model-call failure into a message the user can act on:
        /// a provider rejection names the status and points at Setup,
        /// anything else stays a connectivity problem.
        /// </summary>
        public static CopilotUnavailableException FromModelFailure(Exception ex)
        {
            var status = StatusOf(ex);
            if (status != null)
                return ForProviderStatus(status.Value, ex);
            if (ex is OperationCanceledException)
                return new CopilotUnavailableException(
                    "The AI request timed out. Try again in a moment.", ex);
            return new CopilotUnavailableException(
                "The assistant could not reach the language model. Check provider settings and try again.", ex);
        }

        /// <summary>
        /// Maps one provider HTTP status to a message that says what to fix.
        /// Kept public and pure so the mapping is tested without a provider.
        /// </summary>
        public static CopilotUnavailableException ForProviderStatus(int status, Exception inner) => status switch
        {
            401 or 403 => new CopilotUnavailableException(
                "The AI provider rejected the API key. Update it in Setup, then try again.", inner),
            404 => new CopilotUnavailableException(
                "The AI provider could not find that model. Check the model id in Setup.", inner),
            408 => new CopilotUnavailableException(
                "The AI provider timed out. Try again in a moment.", inner),
            429 => new CopilotUnavailableException(
                "The AI provider is rate-limiting requests right now. Wait a moment and try again.", inner),
            >= 500 => new CopilotUnavailableException(
                "The AI provider is temporarily unavailable. Try again in a moment.", inner),
            _ => new CopilotUnavailableException(
                $"The AI provider rejected the request ({StatusLabel(status)}). " +
                "Check the model id and API key in Setup, then try again.", inner)
        };

        private static string StatusLabel(int status) =>
            Enum.IsDefined(typeof(System.Net.HttpStatusCode), status)
                ? ((System.Net.HttpStatusCode)status).ToString()
                : status.ToString();

        private static int? StatusOf(Exception ex) => ex switch
        {
            Microsoft.SemanticKernel.HttpOperationException http when http.StatusCode != null => (int)http.StatusCode.Value,
            System.ClientModel.ClientResultException provider => provider.Status,
            _ => null
        };
    }
}
