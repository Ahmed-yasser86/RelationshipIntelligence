namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// One function invocation observed during an agent turn: which tool ran
    /// and what it returned. Held in memory for the lifetime of that turn.
    /// </summary>
    public sealed record CopilotToolCall(string PluginName, string FunctionName, string Result);
}
