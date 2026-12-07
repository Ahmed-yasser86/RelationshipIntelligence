using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using ServiceContracts;
using System;
using System.Text.Json;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Audit trail for mutating co-pilot tools. Every invocation of the
    /// "actions" plugin is logged with the user, tool, outcome, and a
    /// PII-minimized payload; read-only tools are untouched. The production
    /// Serilog pipeline persists these structured entries to the log store.
    /// </summary>
    public sealed class MutatingToolAuditFilter : IFunctionInvocationFilter
    {
        public const string MutatingPlugin = "actions";

        private readonly ICurrentUserService _currentUser;
        private readonly ILogger<MutatingToolAuditFilter> _logger;

        public MutatingToolAuditFilter(
            ICurrentUserService currentUser,
            ILogger<MutatingToolAuditFilter> logger)
        {
            _currentUser = currentUser;
            _logger = logger;
        }

        public async Task OnFunctionInvocationAsync(
            FunctionInvocationContext context,
            Func<FunctionInvocationContext, Task> next)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            if (!string.Equals(context.Function.PluginName, MutatingPlugin, StringComparison.OrdinalIgnoreCase))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            var tool = context.Function.Name;
            var userId = _currentUser.UserId;
            var payload = AuditPayload.Summarize(context.Arguments);
            try
            {
                await next(context).ConfigureAwait(false);
                _logger.LogInformation(
                    "CopilotMutation {Tool} {UserId} {Outcome} {Payload}",
                    tool, userId, Outcome(context.Result), payload);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "CopilotMutation {Tool} {UserId} {Outcome} {Payload}",
                    tool, userId, "failed", payload);
                throw;
            }
        }

        private static string Outcome(FunctionResult? result)
        {
            var text = result?.ToString();
            if (string.IsNullOrWhiteSpace(text))
                return "ok";
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (doc.RootElement.TryGetProperty("error", out _))
                        return "error";
                    if (doc.RootElement.TryGetProperty("needsConfirmation", out var confirm)
                        && confirm.ValueKind == JsonValueKind.True)
                        return "confirmation-required";
                }
            }
            catch (JsonException) { }
            return "ok";
        }
    }
}
