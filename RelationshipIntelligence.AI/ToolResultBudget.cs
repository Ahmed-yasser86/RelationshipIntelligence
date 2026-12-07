using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Bounds one tool result before it enters the model context. Large arrays
    /// become an explicit envelope (truncated/shown/total/items), long strings
    /// are cut with a marker, and unparseable text is cut as text. The shape of
    /// small results is never changed.
    /// </summary>
    public static class ToolResultBudget
    {
        public const int DefaultMaxChars = 12000;

        public const int DefaultMaxRows = 25;

        private const int MaxDepth = 8;

        private const int MaxStringLength = 1000;

        public static string Apply(string? result, int maxChars = DefaultMaxChars, int maxRows = DefaultMaxRows)
        {
            if (string.IsNullOrEmpty(result))
                return string.Empty;
            if (result.Length <= maxChars)
                return result;

            try
            {
                var rows = Math.Max(1, maxRows);
                var json = Trim(result, rows);
                while (json.Length > maxChars && rows > 1)
                {
                    rows = Math.Max(1, rows / 2);
                    json = Trim(result, rows);
                }
                return json.Length <= maxChars ? json : TruncateText(result, maxChars);
            }
            catch (JsonException)
            {
                return TruncateText(result, maxChars);
            }
        }

        private static string Trim(string json, int maxRows)
        {
            var node = JsonNode.Parse(json);
            return TrimNode(node, maxRows, 0)?.ToJsonString() ?? json;
        }

        private static JsonNode? TrimNode(JsonNode? node, int maxRows, int depth)
        {
            if (node == null || depth > MaxDepth)
                return node;

            switch (node)
            {
                case JsonObject obj:
                    foreach (var key in obj.Select(pair => pair.Key).ToList())
                    {
                        var trimmedValue = TrimNode(obj[key], maxRows, depth + 1);
                        if (!ReferenceEquals(trimmedValue, obj[key]))
                            obj[key] = trimmedValue;
                    }
                    return obj;

                case JsonArray array:
                    var total = array.Count;
                    for (var i = array.Count - 1; i >= maxRows; i--)
                        array.RemoveAt(i);
                    for (var i = 0; i < array.Count; i++)
                    {
                        var trimmedItem = TrimNode(array[i], maxRows, depth + 1);
                        if (!ReferenceEquals(trimmedItem, array[i]))
                            array[i] = trimmedItem;
                    }
                    if (total <= maxRows)
                        return array;
                    return new JsonObject
                    {
                        ["truncated"] = true,
                        ["shown"] = array.Count,
                        ["total"] = total,
                        ["items"] = array.DeepClone()
                    };

                case JsonValue value:
                    if (value.TryGetValue<string>(out var text) && text.Length > MaxStringLength)
                        return JsonValue.Create(text[..MaxStringLength] + " … (truncated)");
                    return value;

                default:
                    return node;
            }
        }

        private static string TruncateText(string text, int maxChars)
        {
            var limit = Math.Max(100, maxChars);
            return text.Length <= limit
                ? text
                : text[..limit] + $"\n… (truncated, showing first {limit} of {text.Length} characters)";
        }
    }
}
