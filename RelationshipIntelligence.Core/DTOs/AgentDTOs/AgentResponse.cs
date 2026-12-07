using ServiceContracts.DTOs.CopilotDTOs;
using System;
using System.Collections.Generic;

namespace ServiceContracts.DTOs.AgentDTOs
{
    public class AgentResponse
    {
        public Guid SessionId { get; set; }

        public string Text { get; set; } = string.Empty;

        public List<CopilotCitation> Citations { get; set; } = new();

        public List<AgentEvidence> Evidence { get; set; } = new();

        public List<AgentAction> Actions { get; set; } = new();

        public AgentWorkingState? WorkingState { get; set; }

        public AgentClarification? NeedsInput { get; set; }

        public bool LimitedContext { get; set; }

        /// <summary>
        /// User-facing retrieval progress: concise activity states, never
        /// chain-of-thought. Rendered as progress while the agent investigates.
        /// </summary>
        public List<string> Activity { get; set; } = new();

        /// <summary>Structured view of the answer (claims, follow-up, limits).</summary>
        public AgentAnswer Answer { get; set; } = new();

        /// <summary>Version of the prompt set that produced this answer.</summary>
        public string PromptVersion { get; set; } = string.Empty;
    }
}
