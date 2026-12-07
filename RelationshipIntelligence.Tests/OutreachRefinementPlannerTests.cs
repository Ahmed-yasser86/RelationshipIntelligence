using FluentAssertions;
using RelationshipIntelligence.AI;
using System;
using System.Linq;
using Xunit;

namespace CRUDTests
{
    /// <summary>
    /// A follow-up like "yes, just Mohamed" or "remove Tarek" must narrow the
    /// existing outreach batch. The regression this guards: every follow-up
    /// was applied as a global instruction, so "prepare" drafted for all 11
    /// people even after the user asked for one.
    /// </summary>
    public class OutreachRefinementPlannerTests
    {
        private static OutreachMemberRef Member(string name, bool excluded = false) =>
            new(Guid.NewGuid(), Guid.NewGuid(), name, excluded);

        [Fact]
        public void Plan_NoNames_CannotApply()
        {
            var plan = OutreachRefinementPlanner.Plan(
                new[] { Member("Mohamed Farouk"), Member("Tarek Mansour") },
                Array.Empty<string>(),
                Array.Empty<string>());

            plan.CanApply.Should().BeFalse();
            plan.Message.Should().BeEmpty();
            plan.ExcludeMemberIds.Should().BeEmpty();
        }

        [Fact]
        public void Plan_KeepOnly_ExcludesEveryoneElse()
        {
            var mohamed = Member("Mohamed Farouk");
            var tarek = Member("Tarek Mansour");
            var yasmine = Member("Yasmine Riad");

            var plan = OutreachRefinementPlanner.Plan(
                new[] { mohamed, tarek, yasmine },
                new[] { "mohamed farouk" },
                Array.Empty<string>());

            plan.CanApply.Should().BeTrue();
            plan.KeepMemberIds.Should().ContainSingle().Which.Should().Be(mohamed.MemberId);
            plan.ExcludeMemberIds.Should().BeEquivalentTo(new[] { tarek.MemberId, yasmine.MemberId });
            plan.Message.Should().Contain("Mohamed Farouk");
        }

        [Fact]
        public void Plan_PartialName_MatchesWholeTokensOnly()
        {
            var mohamed = Member("Mohamed Farouk");
            var tarek = Member("Tarek Mansour");

            var plan = OutreachRefinementPlanner.Plan(
                new[] { mohamed, tarek },
                new[] { "mohamed" },
                Array.Empty<string>());

            plan.CanApply.Should().BeTrue();
            plan.KeepMemberIds.Should().ContainSingle().Which.Should().Be(mohamed.MemberId);
        }

        [Fact]
        public void Plan_Remove_ExcludesOnlyThatMember()
        {
            var mohamed = Member("Mohamed Farouk");
            var tarek = Member("Tarek Mansour");

            var plan = OutreachRefinementPlanner.Plan(
                new[] { mohamed, tarek },
                Array.Empty<string>(),
                new[] { "Tarek" });

            plan.CanApply.Should().BeTrue();
            plan.ExcludeMemberIds.Should().ContainSingle().Which.Should().Be(tarek.MemberId);
            plan.KeepMemberIds.Should().Contain(mohamed.MemberId);
        }

        [Fact]
        public void Plan_KeepAndRemove_SamePerson_RemoveWins()
        {
            var mohamed = Member("Mohamed Farouk");
            var tarek = Member("Tarek Mansour");

            var plan = OutreachRefinementPlanner.Plan(
                new[] { mohamed, tarek },
                new[] { "Tarek" },
                new[] { "Tarek" });

            plan.CanApply.Should().BeTrue();
            plan.KeepMemberIds.Should().BeEmpty();
            plan.ExcludeMemberIds.Should().BeEquivalentTo(new[] { mohamed.MemberId, tarek.MemberId });
        }

        [Fact]
        public void Plan_UnmatchedName_CannotApplyAndSaysSo()
        {
            var plan = OutreachRefinementPlanner.Plan(
                new[] { Member("Mohamed Farouk") },
                new[] { "Dina Samir" },
                Array.Empty<string>());

            plan.CanApply.Should().BeFalse();
            plan.Message.Should().Contain("Dina Samir");
            plan.ExcludeMemberIds.Should().BeEmpty();
        }

        [Fact]
        public void Plan_AmbiguousName_AsksInsteadOfGuessing()
        {
            var first = Member("Mohamed Farouk");
            var second = Member("Mohamed Ali");

            var plan = OutreachRefinementPlanner.Plan(
                new[] { first, second },
                new[] { "Mohamed" },
                Array.Empty<string>());

            plan.CanApply.Should().BeFalse();
            plan.Message.Should().Contain("Mohamed Farouk").And.Contain("Mohamed Ali");
            plan.ExcludeMemberIds.Should().BeEmpty();
        }

        [Fact]
        public void Plan_AlreadyExcludedMembers_AreNotCountedAgain()
        {
            var mohamed = Member("Mohamed Farouk");
            var tarek = Member("Tarek Mansour", excluded: true);

            var plan = OutreachRefinementPlanner.Plan(
                new[] { mohamed, tarek },
                new[] { "Mohamed Farouk" },
                Array.Empty<string>());

            plan.CanApply.Should().BeTrue();
            plan.ExcludeMemberIds.Should().BeEmpty();
            plan.KeepMemberIds.Should().ContainSingle().Which.Should().Be(mohamed.MemberId);
        }

        [Fact]
        public void Plan_SingleActiveMember_IsIdempotent()
        {
            var mohamed = Member("Mohamed Farouk");

            var plan = OutreachRefinementPlanner.Plan(
                new[] { mohamed },
                new[] { "Mohamed" },
                Array.Empty<string>());

            plan.CanApply.Should().BeTrue();
            plan.KeepMemberIds.Should().ContainSingle().Which.Should().Be(mohamed.MemberId);
            plan.ExcludeMemberIds.Should().BeEmpty();
        }
    }
}
