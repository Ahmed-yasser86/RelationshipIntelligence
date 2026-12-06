using System;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Id parsing shared by every relationship tool: a malformed id is a
    /// tool-level error message, never an exception.
    /// </summary>
    internal static class ToolIds
    {
        public static Guid? Parse(string value) =>
            Guid.TryParse(value, out var id) ? id : null;
    }
}
