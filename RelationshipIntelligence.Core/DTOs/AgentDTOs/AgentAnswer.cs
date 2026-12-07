using System;
using System.Collections.Generic;

namespace ServiceContracts.DTOs.AgentDTOs
{
    /// <summary>One statement in an answer, with the people it is grounded in.</summary>
    public class AgentClaim
    {
        public string Text { get; set; } = string.Empty;

        public List<Guid> PersonIds { get; set; } = new();
    }

    /// <summary>
    /// Stable structured-answer contract. `Text` is always the answer shown to
    /// the user; claims are optional and may only reference people the turn's
    /// tools actually returned.
    /// </summary>
    public class AgentAnswer
    {
        public string Kind { get; set; } = "answer";

        public string Text { get; set; } = string.Empty;

        public List<AgentClaim> Claims { get; set; } = new();

        public string? FollowUp { get; set; }

        public List<string> Limitations { get; set; } = new();
    }
}
