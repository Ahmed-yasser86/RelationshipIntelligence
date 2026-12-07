using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Emits untrusted values as provenance-tagged, delimited data blocks.
    /// A value can never close its own block: closing sequences inside the
    /// content are escaped, so injected text stays data.
    /// </summary>
    public static class PromptContext
    {
        public const int DefaultMaxChars = 2000;

        private static readonly Regex SafeLabel = new("^[a-z0-9_-]{1,40}$", RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

        public static string Block(string label, string? value, int maxChars = DefaultMaxChars)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            var safe = SafeLabel.IsMatch(label) ? label : "context";
            return $"<{safe}>\n{Escape(Truncate(value.Trim(), maxChars))}\n</{safe}>";
        }

        public static string BlockLines(string label, IEnumerable<string>? lines, int maxChars = DefaultMaxChars)
        {
            var content = string.Join(
                "\n",
                (lines ?? Enumerable.Empty<string>())
                    .Where(line => !string.IsNullOrWhiteSpace(line))
                    .Select(line => line.Trim()));
            return Block(label, content, maxChars);
        }

        private static string Escape(string value)
        {
            // Break any closing-tag sequence ("</label") the content contains.
            var escaped = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] == '<' && i + 1 < value.Length && value[i + 1] == '/')
                {
                    escaped.Append("<\\/");
                    i++;
                    continue;
                }
                escaped.Append(value[i]);
            }
            return escaped.ToString();
        }

        private static string Truncate(string value, int maxChars)
        {
            var limit = Math.Max(50, maxChars);
            return value.Length <= limit
                ? value
                : value[..limit] + " … (truncated)";
        }
    }
}
