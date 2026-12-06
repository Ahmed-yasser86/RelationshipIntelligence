using System;
using System.Collections.Generic;
using System.Linq;

namespace RelationshipIntelligence.AI
{
    /// <summary>One prompt with a stable id and the version of its text.</summary>
    public sealed record PromptDescriptor(string Id, string Version, string Text);

    /// <summary>
    /// The single list of prompts the agent can send. The text still lives in
    /// <see cref="CopilotPrompts"/>; this registry makes each prompt addressable
    /// and records which version produced an answer.
    /// </summary>
    public static class PromptRegistry
    {
        public const string CopilotSystem = "copilot.system";

        public const string OutreachIntent = "copilot.outreach-intent";

        public static IReadOnlyList<PromptDescriptor> All { get; } = new[]
        {
            new PromptDescriptor(CopilotSystem, CopilotPrompts.Version, CopilotPrompts.System),
            new PromptDescriptor(OutreachIntent, CopilotPrompts.Version, CopilotPrompts.OutreachIntentParser)
        };

        public static PromptDescriptor Get(string id) =>
            All.FirstOrDefault(prompt => string.Equals(prompt.Id, id, StringComparison.Ordinal))
            ?? throw new KeyNotFoundException($"No prompt registered with id '{id}'.");
    }
}
