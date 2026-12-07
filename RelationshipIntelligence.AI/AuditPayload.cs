using Microsoft.SemanticKernel;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Reduces tool arguments to an audit-safe payload: ids, booleans, numbers
    /// and short enum-like tokens are kept; free text is replaced by its length
    /// so personal notes never reach the logs.
    /// </summary>
    public static class AuditPayload
    {
        public const int MaxKeys = 20;

        private static readonly Regex SafeToken = new("^[A-Za-z0-9_.:-]{1,24}$", RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

        public static string Summarize(KernelArguments? arguments)
        {
            if (arguments == null || arguments.Count == 0)
                return "{}";

            var safe = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in arguments.Take(MaxKeys))
                safe[pair.Key] = SummarizeValue(pair.Value);
            return JsonSerializer.Serialize(safe);
        }

        private static string SummarizeValue(object? value) => value switch
        {
            null => "null",
            bool flag => flag ? "true" : "false",
            Guid id => id.ToString(),
            int or long or short or double or float or decimal => Convert.ToString(value, CultureInfo.InvariantCulture)!,
            string text when Guid.TryParse(text, out _) => text,
            string text when SafeToken.IsMatch(text) => text,
            string text => $"[redacted {text.Length} chars]",
            _ => $"[{value.GetType().Name}]"
        };
    }
}
