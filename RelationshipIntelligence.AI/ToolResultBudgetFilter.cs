using Microsoft.SemanticKernel;
using System;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Caps every tool result before the model sees it. Registered ahead of the
    /// tool-call recorder so evidence keeps the full result while context stays
    /// bounded.
    /// </summary>
    public sealed class ToolResultBudgetFilter : IFunctionInvocationFilter
    {
        private readonly int _maxChars;
        private readonly int _maxRows;

        public ToolResultBudgetFilter(
            int maxChars = ToolResultBudget.DefaultMaxChars,
            int maxRows = ToolResultBudget.DefaultMaxRows)
        {
            _maxChars = maxChars;
            _maxRows = maxRows;
        }

        public async Task OnFunctionInvocationAsync(
            FunctionInvocationContext context,
            Func<FunctionInvocationContext, Task> next)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(next);

            await next(context).ConfigureAwait(false);

            if (context.Result is null)
                return;

            var text = context.Result.ToString();
            var budgeted = ToolResultBudget.Apply(text, _maxChars, _maxRows);
            if (!string.Equals(budgeted, text, StringComparison.Ordinal))
                context.Result = new FunctionResult(context.Function, budgeted);
        }
    }
}
