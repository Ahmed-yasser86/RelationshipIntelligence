using FluentAssertions;
using Microsoft.SemanticKernel;
using RelationshipIntelligence.AI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Evidence must describe what the answer was built from. The regression
    /// this guards: an unfocused answer used to attach the top of the attention
    /// queue verbatim, so every question showed the same three people.
    /// </summary>
    public class CopilotEvidenceBuilderTests
    {
        private static readonly JsonSerializerOptions CamelCase = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private static string Json(object value) => JsonSerializer.Serialize(value, CamelCase);

        private static CopilotToolCall Call(string function, object result) =>
            new("relationships", function, Json(result));

        [Fact]
        public void Build_NoToolCalls_ReturnsNoEvidence()
        {
            // Never invent evidence when nothing was read.
            var bundle = CopilotEvidenceBuilder.Build(
                Array.Empty<CopilotToolCall>(),
                "Your top organization is Proceedit.");

            bundle.Evidence.Should().BeEmpty();
            bundle.Citations.Should().BeEmpty();
        }

        [Fact]
        public void Build_OrganizationAnswer_PutsMentionedOrganizationFirst()
        {
            var result = new
            {
                observed = true,
                count = 3,
                organizations = new[]
                {
                    new { circleId = Guid.NewGuid(), name = "Ex: NilePay", memberCount = 2 },
                    new { circleId = Guid.NewGuid(), name = "Proceedit", memberCount = 16 },
                    new { circleId = Guid.NewGuid(), name = "Acme", memberCount = 1 }
                }
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("ListOrganizationsAsync", result) },
                "You have the most contacts from Proceedit, with 16 people in your network.");

            bundle.Evidence.Should().HaveCount(3);
            bundle.Evidence[0].Title.Should().Be("Proceedit");
            bundle.Evidence[0].Detail.Should().Contain("16");
            bundle.Evidence[0].RefKind.Should().Be("organization");
            bundle.Evidence.Select(e => e.Title).Should().ContainInOrder("Proceedit", "Ex: NilePay", "Acme");
        }

        [Fact]
        public void Build_PersonSearch_ReturnsPeopleWithDerivedState()
        {
            var mohamedId = Guid.NewGuid();
            var tarekId = Guid.NewGuid();
            var result = new
            {
                observed = true,
                count = 2,
                members = new object[]
                {
                    new
                    {
                        personId = mohamedId,
                        name = "Mohamed Farouk",
                        organizations = new[] { "Proceedit" },
                        roles = new[] { "Engineer" },
                        state = new { band = "Drifting", urgency = 90, lastContactAtUtc = "2026-08-06T00:00:00Z" }
                    },
                    new
                    {
                        personId = tarekId,
                        name = "Tarek Mansour",
                        organizations = new[] { "Ex: NilePay" },
                        roles = new[] { "Sales" },
                        state = new { band = "Drifting", urgency = 86, lastContactAtUtc = "2026-11-07T00:00:00Z" }
                    }
                }
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("QueryContactsAsync", result) },
                "Mohamed Farouk is the one drifting most.");

            bundle.Evidence.Should().HaveCount(2);
            bundle.Evidence[0].Title.Should().Be("Mohamed Farouk");
            bundle.Evidence[0].Detail.Should().Contain("Proceedit").And.Contain("Drifting").And.Contain("90");
            bundle.Evidence[0].Kind.Should().Be("derived");
            bundle.Evidence[0].RefId.Should().Be(mohamedId);
            bundle.Evidence[0].RefKind.Should().Be("person");
            bundle.Citations.Should().ContainSingle(c => c.Id == mohamedId && c.Kind == "person");
        }

        [Fact]
        public void Build_SamePersonFromTwoTools_IsDeduplicated()
        {
            var id = Guid.NewGuid();
            var search = new[]
            {
                new { personId = id, name = "Mohamed Farouk", organizations = new[] { "Proceedit" }, roles = new[] { "Engineer" } }
            };
            var queue = new[]
            {
                new
                {
                    personId = id,
                    name = "Mohamed Farouk",
                    band = "Drifting",
                    urgencyScore = 90,
                    interactionCount = 3,
                    silenceDays = 121,
                    evidenceStatus = "Established"
                }
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("SearchPeopleAsync", search), Call("GetAttentionItemsAsync", queue) },
                "Mohamed Farouk needs attention.");

            bundle.Evidence.Where(e => e.Title == "Mohamed Farouk").Should().ContainSingle();
        }

        [Fact]
        public void Build_MalformedToolResult_IsSkippedWithoutThrowing()
        {
            var bundle = CopilotEvidenceBuilder.Build(
                new[] { new CopilotToolCall("relationships", "QueryContactsAsync", "not json at all") },
                "Proceedit has the most people.");

            bundle.Evidence.Should().BeEmpty();
        }

        [Fact]
        public void Build_UpcomingEvents_ReturnsEventEvidence()
        {
            var personId = Guid.NewGuid();
            var result = new[]
            {
                new
                {
                    eventId = Guid.NewGuid(),
                    personId,
                    personName = "Aisha Bello",
                    type = "Birthday",
                    title = "Birthday",
                    occurrenceDate = "2026-12-08",
                    inDays = 2,
                    importance = 3
                }
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("GetUpcomingEventsAsync", result) },
                "Aisha Bello's birthday is coming up.");

            bundle.Evidence.Should().ContainSingle();
            bundle.Evidence[0].Title.Should().Be("Aisha Bello");
            bundle.Evidence[0].Detail.Should().Contain("Birthday").And.Contain("2d");
            bundle.Evidence[0].RefId.Should().Be(personId);
        }

        [Fact]
        public void Build_AttentionQueue_ShowsRankedPeopleWithSignals()
        {
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var result = new[]
            {
                new
                {
                    personId = first,
                    name = "Mohamed Farouk",
                    band = "Drifting",
                    urgencyScore = 90,
                    interactionCount = 3,
                    silenceDays = 121,
                    evidenceStatus = "Established"
                },
                new
                {
                    personId = second,
                    name = "Tarek Mansour",
                    band = "Drifting",
                    urgencyScore = 86,
                    interactionCount = 1,
                    silenceDays = 28,
                    evidenceStatus = "EarlyEstimate"
                }
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("GetAttentionItemsAsync", result) },
                "Mohamed Farouk and Tarek Mansour need attention.");

            bundle.Evidence.Should().HaveCount(2);
            bundle.Evidence[0].Title.Should().Be("Mohamed Farouk");
            bundle.Evidence[0].Detail.Should().Contain("Drifting").And.Contain("90").And.Contain("3 interactions").And.Contain("121d");
        }

        [Fact]
        public void Build_MoreCandidatesThanCap_KeepsTheMost()
        {
            var result = new
            {
                observed = true,
                count = 10,
                organizations = Enumerable.Range(1, 10)
                    .Select(i => new { circleId = Guid.NewGuid(), name = $"Org {i}", memberCount = i })
                    .ToArray()
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("ListOrganizationsAsync", result) },
                "Org 10 is the biggest.");

            bundle.Evidence.Should().HaveCount(CopilotEvidenceBuilder.MaxEvidence);
            bundle.Evidence[0].Title.Should().Be("Org 10");
        }

        [Fact]
        public void Build_FollowUps_ShowWhoseCommitmentEachItemIs()
        {
            var salma = Guid.NewGuid();
            var result = new[]
            {
                new
                {
                    personName = "Salma El-Sayed",
                    personId = salma,
                    title = "Send crit notes on checkout flow",
                    detail = "Promised after the last crit; due this week."
                }
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("FindPendingFollowUpsAsync", result) },
                "No pending follow-ups for Dina. Salma El-Sayed still owes the crit notes.");

            bundle.Evidence.Should().ContainSingle();
            bundle.Evidence[0].Title.Should().Be("Send crit notes on checkout flow");
            bundle.Evidence[0].Detail.Should().Contain("Salma El-Sayed");
        }

        [Fact]
        public void Build_Clusters_ShowsTheMembersOfTheBiggestCluster()
        {
            var result = new[]
            {
                new { size = 2, members = new[] { "Sara", "Omar" } },
                new { size = 1, members = new[] { "Lina" } }
            };

            var bundle = CopilotEvidenceBuilder.Build(
                new[] { Call("GetLargestClustersAsync", result) },
                "Your biggest cluster is Sara and Omar.");

            bundle.Evidence.Should().HaveCount(3);
            bundle.Evidence[0].Title.Should().Be("Sara");
            bundle.Evidence[0].Detail.Should().Contain("2 people");
            bundle.Evidence.Select(e => e.Title).Should().ContainInOrder("Sara", "Omar", "Lina");
        }

        [Fact]
        public async Task Recorder_RecordsInvokedFunctionAndResult()
        {
            var kernel = Kernel.CreateBuilder().Build();
            kernel.Plugins.AddFromObject(new RecorderProbe(), "probe");
            var recorder = new CopilotToolCallRecorder();
            kernel.FunctionInvocationFilters.Add(recorder);

            var result = await kernel.InvokeAsync("probe", "Echo", new KernelArguments { ["text"] = "hello" });

            result.ToString().Should().Contain("hello");
            recorder.Calls.Should().ContainSingle();
            recorder.Calls[0].PluginName.Should().Be("probe");
            recorder.Calls[0].FunctionName.Should().Be("Echo");
            recorder.Calls[0].Result.Should().Contain("hello");
        }

        public sealed class RecorderProbe
        {
            [KernelFunction]
            public string Echo(string text) => $"echo:{text}";
        }
    }
}
