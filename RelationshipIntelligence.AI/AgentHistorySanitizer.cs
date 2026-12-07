using ServiceContracts.DTOs.CopilotDTOs;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// The conversation history is client-supplied prompt input. Keep the last
    /// few turns, allow only user/assistant roles, drop empties, and bound each
    /// turn so a client cannot flood the context window.
    /// </summary>
    public static class AgentHistorySanitizer
    {
        public const int MaxTurns = 8;

        public const int MaxTextLength = 4000;

        public static List<ChatTurnDto> Sanitize(IEnumerable<ChatTurnDto>? history)
        {
            if (history == null)
                return new List<ChatTurnDto>();

            return history
                .Where(turn => turn != null)
                .Select(turn => new ChatTurnDto
                {
                    Role = (turn.Role ?? string.Empty).Trim(),
                    Text = Truncate((turn.Text ?? string.Empty).Trim())
                })
                .Where(turn =>
                    !string.IsNullOrEmpty(turn.Text)
                    && (string.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase)))
                .TakeLast(MaxTurns)
                .ToList();
        }

        private static string Truncate(string text) =>
            text.Length <= MaxTextLength
                ? text
                : text[..(MaxTextLength - 1)] + "…";
    }
}
