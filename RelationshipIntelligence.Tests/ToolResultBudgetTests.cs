using FluentAssertions;
using Microsoft.SemanticKernel;
using RelationshipIntelligence.AI;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Tool output is prompt input. A wide contact query must not be able to
    /// flood the context window: cap rows and long strings, keep the JSON
    /// readable, and say explicitly what was cut.
    /// </summary>
    public class ToolResultBudgetTests
    {
        private static string PeopleJson(int count) => JsonSerializer.Serialize(new
        {
            observed = true,
            count,
            members = Enumerable.Range(1, count).Select(i => new
            {
                personId = System.Guid.NewGuid(),
                name = $"Person {i}",
                organizations = new[] { "Proceedit" },
                roles = new[] { "Engineer" },
                state = new { band = "Drifting", urgency = 90, lastContactAtUtc = "2026-08-06T00:00:00Z" }
            })
        });

        [Fact]
        public void Apply_ShortResult_IsUnchanged()
        {
            var json = """{"observed":true,"count":1}""";

            ToolResultBudget.Apply(json).Should().Be(json);
        }

        [Fact]
        public void Apply_Empty_ReturnsEmpty()
        {
            ToolResultBudget.Apply(null).Should().BeEmpty();
            ToolResultBudget.Apply("").Should().BeEmpty();
        }

        [Fact]
        public void Apply_LargePersonList_IsCappedWithCounts()
        {
            var json = PeopleJson(200);

            var result = ToolResultBudget.Apply(json, maxChars: 2000, maxRows: 10);

            using var doc = JsonDocument.Parse(result);
            var members = doc.RootElement.GetProperty("members");
            members.GetProperty("truncated").GetBoolean().Should().BeTrue();
            members.GetProperty("total").GetInt32().Should().Be(200);
            members.GetProperty("items").GetArrayLength().Should().BeLessThanOrEqualTo(10);
        }

        [Fact]
        public void Apply_LongStrings_AreCut()
        {
            var json = JsonSerializer.Serialize(new
            {
                members = new[] { new { name = new string('x', 5000) } }
            });

            var result = ToolResultBudget.Apply(json, maxChars: 1000, maxRows: 10);

            result.Should().Contain("truncated");
            result.Length.Should().BeLessThan(2000);
        }

        [Fact]
        public void Apply_InvalidJson_IsCutAsText()
        {
            var raw = new string('x', 50_000);

            var result = ToolResultBudget.Apply(raw, maxChars: 1000);

            result.Length.Should().BeLessThan(1200);
            result.Should().Contain("truncated");
        }

        [Fact]
        public void Apply_TopLevelArray_IsCapped()
        {
            var json = JsonSerializer.Serialize(Enumerable.Range(1, 100)
                .Select(i => new { personId = System.Guid.NewGuid(), name = $"Person {i}" }));

            var result = ToolResultBudget.Apply(json, maxChars: 500, maxRows: 5);

            using var doc = JsonDocument.Parse(result);
            doc.RootElement.GetProperty("items").GetArrayLength().Should().BeLessThanOrEqualTo(5);
        }

        [Fact]
        public async Task Filter_CapsTheResultTheModelSees()
        {
            var kernel = Kernel.CreateBuilder().Build();
            kernel.Plugins.AddFromObject(new BigProbe(), "probe");
            kernel.FunctionInvocationFilters.Add(new ToolResultBudgetFilter(maxChars: 500, maxRows: 10));

            var result = await kernel.InvokeAsync("probe", "Big");

            result.ToString().Length.Should().BeLessThan(1000);
        }

        public sealed class BigProbe
        {
            [KernelFunction]
            public string Big() => JsonSerializer.Serialize(Enumerable.Range(1, 100)
                .Select(i => new { name = $"Person {i}", note = new string('x', 100) }));
        }
    }
}
