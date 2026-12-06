using FluentAssertions;
using RelationshipIntelligence.AI;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// Every prompt the agent sends must be identifiable and versioned, so an
    /// answer can be traced back to the exact prompt that produced it.
    /// </summary>
    public class PromptRegistryTests
    {
        [Fact]
        public void All_IdsAndVersionsAreUniqueAndNonEmpty()
        {
            PromptRegistry.All.Should().NotBeEmpty();
            PromptRegistry.All.Select(p => p.Id).Should().OnlyHaveUniqueItems();
            PromptRegistry.All.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.Id));
            PromptRegistry.All.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.Version));
            PromptRegistry.All.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.Text));
        }

        [Fact]
        public void Get_KnownId_ReturnsTheSameTextAsThePromptSource()
        {
            PromptRegistry.Get(PromptRegistry.CopilotSystem).Text.Should().Be(CopilotPrompts.System);
            PromptRegistry.Get(PromptRegistry.OutreachIntent).Text.Should().Be(CopilotPrompts.OutreachIntentParser);
        }

        [Fact]
        public void Get_UnknownId_Throws()
        {
            FluentActions.Invoking(() => PromptRegistry.Get("nope"))
                .Should().Throw<KeyNotFoundException>();
        }

        [Fact]
        public void Get_ReturnsTheCurrentVersion()
        {
            PromptRegistry.Get(PromptRegistry.CopilotSystem).Version.Should().Be(CopilotPrompts.Version);
        }
    }
}
