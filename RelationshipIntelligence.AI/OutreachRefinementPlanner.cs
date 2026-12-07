using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RelationshipIntelligence.AI
{
    /// <summary>One member of an outreach batch, as the refinement planner sees it.</summary>
    public sealed record OutreachMemberRef(Guid MemberId, Guid PersonId, string? Name, bool Excluded);

    /// <summary>
    /// What a narrowing instruction does to a batch. <see cref="CanApply"/> is
    /// false when the instruction names nobody in the batch or names someone
    /// ambiguous; <see cref="Message"/> then explains that to the user instead
    /// of silently changing the wrong people.
    /// </summary>
    public sealed class OutreachRefinementPlan
    {
        public bool CanApply { get; init; }

        public string Message { get; init; } = string.Empty;

        public IReadOnlyList<Guid> KeepMemberIds { get; init; } = Array.Empty<Guid>();

        public IReadOnlyList<Guid> ExcludeMemberIds { get; init; } = Array.Empty<Guid>();
    }

    /// <summary>
    /// Deterministic mapping from "only Mohamed" / "remove Tarek" to the
    /// members to keep and exclude. Pure: no database, no model, no state.
    /// Names match on whole tokens (case-insensitive), never as substrings.
    /// </summary>
    public static class OutreachRefinementPlanner
    {
        public static OutreachRefinementPlan Plan(
            IReadOnlyList<OutreachMemberRef> members,
            IReadOnlyList<string> keepNames,
            IReadOnlyList<string> removeNames)
        {
            var active = (members ?? Array.Empty<OutreachMemberRef>()).Where(m => !m.Excluded).ToList();
            var keep = Normalize(keepNames);
            var remove = Normalize(removeNames);
            if (active.Count == 0 || (keep.Count == 0 && remove.Count == 0))
                return new OutreachRefinementPlan();

            var kept = new List<OutreachMemberRef>();
            foreach (var name in keep)
            {
                var resolved = Resolve(active, name);
                if (resolved.Failure != null)
                    return resolved.Failure;
                kept.Add(resolved.Member!);
            }

            var excluded = new HashSet<Guid>();
            if (keep.Count > 0)
            {
                var keptIds = kept.Select(m => m.MemberId).ToHashSet();
                foreach (var member in active.Where(m => !keptIds.Contains(m.MemberId)))
                    excluded.Add(member.MemberId);
            }

            var removed = new List<OutreachMemberRef>();
            foreach (var name in remove)
            {
                var resolved = Resolve(active, name);
                if (resolved.Failure != null)
                    return resolved.Failure;
                excluded.Add(resolved.Member!.MemberId);
                removed.Add(resolved.Member);
            }

            var keepMemberIds = active
                .Where(m => !excluded.Contains(m.MemberId))
                .Select(m => m.MemberId)
                .ToList();

            return new OutreachRefinementPlan
            {
                CanApply = true,
                KeepMemberIds = keepMemberIds,
                ExcludeMemberIds = excluded.ToList(),
                Message = BuildMessage(kept, removed, excluded.Count)
            };
        }

        private static (OutreachMemberRef? Member, OutreachRefinementPlan? Failure) Resolve(
            IReadOnlyList<OutreachMemberRef> active,
            string name)
        {
            var matches = active.Where(m => NameMatches(m.Name, name)).ToList();
            if (matches.Count == 0)
            {
                return (null, new OutreachRefinementPlan
                {
                    Message = $"I couldn't find \"{name}\" in this batch, so nothing changed."
                });
            }
            if (matches.Count > 1)
            {
                var candidates = string.Join(", ", matches.Select(m => m.Name ?? "contact"));
                return (null, new OutreachRefinementPlan
                {
                    Message = $"\"{name}\" matches more than one person: {candidates}. Which one did you mean?"
                });
            }
            return (matches[0], null);
        }

        private static string BuildMessage(
            IReadOnlyList<OutreachMemberRef> kept,
            IReadOnlyList<OutreachMemberRef> removed,
            int excludedCount)
        {
            var parts = new List<string>();
            if (kept.Count > 0)
            {
                parts.Add($"Kept {string.Join(", ", kept.Select(m => m.Name ?? "contact"))}");
                if (excludedCount > 0)
                    parts[^1] += $" and excluded {excludedCount} other(s) from this batch";
                else
                    parts[^1] += " — nobody else was in the batch";
            }
            else if (excludedCount > 0)
            {
                parts.Add($"Excluded {excludedCount} member(s) from this batch");
            }
            if (removed.Count > 0)
                parts.Add($"removed {string.Join(", ", removed.Select(m => m.Name ?? "contact"))}");
            return string.Join("; ", parts) + ". Say \"prepare\" when you want drafts for the remaining people.";
        }

        private static bool NameMatches(string? memberName, string query)
        {
            if (string.IsNullOrWhiteSpace(memberName))
                return false;
            return Regex.IsMatch(
                memberName,
                $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(query)}(?![\p{{L}}\p{{N}}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100));
        }

        private static List<string> Normalize(IReadOnlyList<string> names) =>
            (names ?? Array.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
    }
}
