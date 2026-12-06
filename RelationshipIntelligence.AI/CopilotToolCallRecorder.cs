using Microsoft.SemanticKernel;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Records every function invocation of one agent turn so the response can
    /// cite what it actually read. One instance per request: no shared state,
    /// no cross-user leakage.
    /// </summary>
    public sealed class CopilotToolCallRecorder : IFunctionInvocationFilter
    {
        private readonly List<CopilotToolCall> _calls = new();

        public IReadOnlyList<CopilotToolCall> Calls => _calls;

        public async Task OnFunctionInvocationAsync(
            FunctionInvocationContext context,
            Func<FunctionInvocationContext, Task> next)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            await next(context).ConfigureAwait(false);

            if (context.Result is null)
                return;

            _calls.Add(new CopilotToolCall(
                context.Function.PluginName ?? string.Empty,
                context.Function.Name,
                context.Result.ToString()));
        }
    }
}
