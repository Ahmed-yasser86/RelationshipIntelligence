using Microsoft.SemanticKernel;
using ServiceContracts;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;

namespace RelationshipIntelligence.AI
{
    /// <summary>
    /// Relationship preference, reminder and defaults tools. Read-only.
    /// </summary>
    public sealed class PreferenceTools
    {
        private readonly IRelationshipPreferenceService _preferences;

        public PreferenceTools(IRelationshipPreferenceService preferences)
        {
            _preferences = preferences;
        }

        [KernelFunction, Description("Get one person's relationship preferences and reminder state: desired cadence, importance, priority, intentional contact, suggestion inclusion, reminder interval and snooze. User intent, not relationship verdict. Read-only.")]
        public async Task<string> GetPreferenceAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            try
            {
                var preference = await _preferences.GetAsync(id.Value);
                if (preference == null)
                    return ToolJson.Serialize(new ToolResults.Observation(false, "No preferences set. Defaults apply."));
                return ToolJson.Serialize(preference);
            }
            catch (KeyNotFoundException)
            {
                return ToolJson.Serialize(new ToolResults.Observation(false, "No such contact."));
            }
        }

        [KernelFunction, Description("List due user-configured reminders: who the user asked to be reminded about, at what interval. Intention, not urgency — a due reminder never means the relationship is urgent. Read-only.")]
        public async Task<string> ListDueRemindersAsync()
        {
            var due = await _preferences.ListDueAsync();
            return ToolJson.Serialize(due);
        }

        [KernelFunction, Description("Get one person's reminder state machine state: Disabled, Idle, Due, Snoozed, Skipped, or Completed. Derived from stored fields, never a separate copy. Viewing this never records an interaction. Read-only.")]
        public async Task<string> GetReminderStateAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            try
            {
                var state = await _preferences.GetReminderStateAsync(id.Value);
                return ToolJson.Serialize(new ToolResults.Preferences.Reminder(id.Value, state));
            }
            catch (KeyNotFoundException)
            {
                return ToolJson.Serialize(new ToolResults.Observation(false, "No such contact."));
            }
        }

        [KernelFunction, Description("Get one person's preference change history: what changed, previous and new values in human terms, when, and through which path (User, Copilot, Import, Default). Read-only.")]
        public async Task<string> GetPreferenceHistoryAsync(
            [Description("The person's id (Guid).")] string personId)
        {
            var id = ToolIds.Parse(personId);
            if (id == null)
                return ToolJson.Serialize(new ToolResults.Failure("Invalid person id."));
            try
            {
                var history = await _preferences.GetHistoryAsync(id.Value);
                return ToolJson.Serialize(history);
            }
            catch (KeyNotFoundException)
            {
                return ToolJson.Serialize(new ToolResults.Observation(false, "No such contact."));
            }
        }

        [KernelFunction, Description("Get the user's global preference defaults: fallback cadence and reminder strictness used only when a person has no explicit preference. Read-only.")]
        public async Task<string> GetGlobalDefaultsAsync()
        {
            var defaults = await _preferences.GetGlobalDefaultsAsync();
            return ToolJson.Serialize(defaults);
        }
    }
}
