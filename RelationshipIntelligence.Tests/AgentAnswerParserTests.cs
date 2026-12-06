using FluentAssertions;
using RelationshipIntelligence.AI;
using ServiceContracts.DTOs.AgentDTOs;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// The answer contract: the model may return a JSON envelope with claims,
    /// but a claim can only reference people the tools actually returned.
    /// Plain text is always a valid answer, and a bad envelope never crashes
    /// the turn.
    /// </summary>
    public class AgentAnswerParserTests
    {
        private static readonly Guid Grounded = Guid.NewGuid();

        private static AgentAnswer Parse(string content, out List<string> issues, params Guid[] grounded) =>
            AgentAnswerParser.Parse(content, grounded.ToHashSet(), out issues);

        [Fact]
        public void Parse_PlainText_IsAnAnswerWithoutClaims()
        {
            var answer = Parse("Mohamed Farouk needs attention first.", out var issues);

            answer.Text.Should().Be("Mohamed Farouk needs attention first.");
            answer.Kind.Should().Be("answer");
            answer.Claims.Should().BeEmpty();
            issues.Should().BeEmpty();
        }

        [Fact]
        public void Parse_JsonEnvelope_ReadsTextClaimsAndFollowUp()
        {
            var payload = JsonSerializer.Serialize(new
            {
                answer = "Mohamed is drifting.",
                claims = new[]
                {
                    new { text = "Quiet for 121 days.", personIds = new[] { Grounded } }
                },
                followUp = "Want a check-in draft?"
            });

            var answer = Parse(payload, out var issues, Grounded);

            answer.Text.Should().Be("Mohamed is drifting.");
            answer.Claims.Should().ContainSingle();
            answer.Claims[0].Text.Should().Be("Quiet for 121 days.");
            answer.Claims[0].PersonIds.Should().BeEquivalentTo(new[] { Grounded });
            answer.FollowUp.Should().Be("Want a check-in draft?");
            issues.Should().BeEmpty();
        }

        [Fact]
        public void Parse_FencedJson_IsUnwrapped()
        {
            var content = "```json\n{\"answer\":\"Proceedit leads.\",\"claims\":[]}\n```";

            var answer = Parse(content, out _);

            answer.Text.Should().Be("Proceedit leads.");
        }

        [Fact]
        public void Parse_ClaimWithUngroundedPerson_IsDroppedAndExplained()
        {
            var fabricated = Guid.NewGuid();
            var payload = JsonSerializer.Serialize(new
            {
                answer = "Someone is at risk.",
                claims = new[]
                {
                    new { text = "Invented claim.", personIds = new[] { fabricated } }
                }
            });

            var answer = Parse(payload, out var issues, Grounded);

            answer.Claims.Should().BeEmpty();
            answer.Limitations.Should().Contain(l => l.Contains("1 claim"));
            issues.Should().Contain(i => i.Contains("ungrounded"));
        }

        [Fact]
        public void Parse_ClaimWithMixedIds_KeepsOnlyGroundedOnes()
        {
            var fabricated = Guid.NewGuid();
            var payload = JsonSerializer.Serialize(new
            {
                answer = "Mohamed is drifting.",
                claims = new[]
                {
                    new { text = "Mixed.", personIds = new[] { Grounded, fabricated } }
                }
            });

            var answer = Parse(payload, out _, Grounded);

            answer.Claims.Should().ContainSingle();
            answer.Claims[0].PersonIds.Should().Equal(Grounded);
        }

        [Fact]
        public void Parse_OversizedText_IsTruncated()
        {
            var answer = Parse(new string('x', AgentAnswerParser.MaxTextLength + 100), out var issues);

            answer.Text.Length.Should().Be(AgentAnswerParser.MaxTextLength);
            issues.Should().Contain(i => i.Contains("truncated"));
        }

        [Fact]
        public void Parse_FollowUp_IsBounded()
        {
            var payload = JsonSerializer.Serialize(new { answer = "ok", followUp = new string('f', 2000) });

            var answer = Parse(payload, out _);

            answer.FollowUp!.Length.Should().Be(AgentAnswerParser.MaxFollowUpLength);
        }

        [Fact]
        public void Parse_TooManyClaims_IsCapped()
        {
            var payload = JsonSerializer.Serialize(new
            {
                answer = "many",
                claims = Enumerable.Range(1, 30)
                    .Select(i => new { text = $"claim {i}", personIds = new[] { Grounded } })
            });

            var answer = Parse(payload, out var issues, Grounded);

            answer.Claims.Should().HaveCount(AgentAnswerParser.MaxClaims);
            issues.Should().Contain(i => i.Contains("claims"));
        }

        [Fact]
        public void Parse_Empty_IsReported()
        {
            var answer = Parse("   ", out var issues);

            answer.Text.Should().BeEmpty();
            issues.Should().Contain("empty-answer");
        }

        [Fact]
        public void Parse_JsonWithoutAnswerField_FallsBackToText()
        {
            const string content = "{\"detail\":\"not the contract\"}";

            var answer = Parse(content, out _);

            answer.Text.Should().Be(content);
            answer.Claims.Should().BeEmpty();
        }
    }
}
