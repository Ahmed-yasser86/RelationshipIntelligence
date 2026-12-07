using System.Text.Json;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// One wire format for every relationship tool: compact camelCase.
    /// The live agent parses personId/name exactly, so this must stay in
    /// a single place instead of being redeclared per capability.
    /// </summary>
    internal static class ToolJson
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        /// <summary>
        /// The single serialization point for tool results. Capabilities never
        /// call <see cref="JsonSerializer"/> directly, so every family shares
        /// one wire format.
        /// </summary>
        public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    }
}
