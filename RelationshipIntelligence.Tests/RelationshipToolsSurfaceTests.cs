using FluentAssertions;
using Microsoft.SemanticKernel;
using RelationshipIntelligence.AI;
using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// The agent prompt and the live model address relationship tools by
    /// exact function name. Splitting the old monolithic query plugin into
    /// capability classes must not rename, drop, or duplicate a tool.
    /// </summary>
    public class RelationshipToolsSurfaceTests
    {
        private static readonly Type[] ToolTypes =
        {
            typeof(PeopleTools),
            typeof(ScoringTools),
            typeof(EventTools),
            typeof(MemoryTools),
            typeof(MeetingTools),
            typeof(InteractionTools),
            typeof(OrganizationTools),
            typeof(OutreachTools),
            typeof(PreferenceTools),
            typeof(DigestTools),
            typeof(NetworkTools),
            typeof(ReviewTools)
        };

        [Fact]
        public void KernelFunctionSurface_IsPinned()
        {
            var names = ToolTypes
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                .Where(m => m.GetCustomAttribute<KernelFunctionAttribute>() != null)
                .Select(m => m.Name)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();

            names.Should().Equal(
                "ExplainAttentionSignalAsync",
                "FindPendingFollowUpsAsync",
                "FindRecentRelationshipChangesAsync",
                "FindRelationshipsOutsideCadenceAsync",
                "FindUpcomingImportantEventsAsync",
                "GetAttentionItemsAsync",
                "GetCadenceAnalysisAsync",
                "GetCommitmentsAsync",
                "GetDigestAsync",
                "GetGlobalDefaultsAsync",
                "GetInteractionHistoryAsync",
                "GetLargestClustersAsync",
                "GetMeetingAsync",
                "GetMeetingHistoryAsync",
                "GetNetworkContextAsync",
                "GetPendingReviewAsync",
                "GetPersonAsync",
                "GetPreferenceAsync",
                "GetPreferenceHistoryAsync",
                "GetRelationshipChangesAsync",
                "GetRelationshipContextAsync",
                "GetRelationshipGoalsAsync",
                "GetRelationshipStateAsync",
                "GetRelationshipTimelineAsync",
                "GetReminderStateAsync",
                "GetUpcomingEventsAsync",
                "ListDueRemindersAsync",
                "ListEventsAsync",
                "ListInteractionsAsync",
                "ListMeetingsAsync",
                "ListMemoriesAsync",
                "ListOrganizationMembersAsync",
                "ListOrganizationsAsync",
                "ListOutreachBatchesAsync",
                "QueryContactsAsync",
                "SearchPeopleAsync",
                "SearchRelationshipsAsync");
        }
    }
}
