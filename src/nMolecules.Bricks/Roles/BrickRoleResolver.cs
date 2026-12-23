using System;
using System.Collections.Generic;
using System.Linq;

namespace NMolecules.Bricks
{
    /// <summary>
    /// Resolves role assignments and turns unresolved role state into Bricks violations.
    /// </summary>
    /// <remarks>
    /// Use this resolver after collecting assignments from attributes, policies, packages or
    /// conventions. It applies suppressions, exclusive role precedence and incompatible combination
    /// checks before dependency rules are evaluated.
    /// </remarks>
    public static class BrickRoleResolver
    {
        /// <summary>
        /// Resolves candidate assignments for one element.
        /// </summary>
        /// <param name="element">The element whose roles should be resolved.</param>
        /// <param name="assignments">Candidate assignments from all providers.</param>
        /// <param name="combinationRules">Combination rules used for exclusive-role resolution.</param>
        /// <returns>The resolved role state for the element.</returns>
        public static BrickResolvedRoles Resolve(
            BrickElement element,
            IEnumerable<BrickRoleAssignment> assignments,
            IEnumerable<BrickRoleCombinationRule> combinationRules)
        {
            var candidates = (assignments ?? Enumerable.Empty<BrickRoleAssignment>()).ToArray();
            var rules = (combinationRules ?? Enumerable.Empty<BrickRoleCombinationRule>()).ToArray();
            var suppressed = new HashSet<BrickRoleAssignment>();
            var conflicted = new HashSet<BrickRoleAssignment>();
            var conflicts = new List<BrickRoleConflict>();
            var suppressingAssignments = candidates
                .Where(candidate => candidate.Behavior == BrickAssignmentBehavior.Suppress)
                .ToArray();

            foreach (var suppressingAssignment in suppressingAssignments)
            {
                foreach (var candidate in candidates)
                {
                    if (candidate.Behavior == BrickAssignmentBehavior.Suppress ||
                        candidate.RoleId != suppressingAssignment.RoleId)
                    {
                        continue;
                    }

                    if (suppressingAssignment.Precedence.CompareTo(candidate.Precedence) >= 0)
                    {
                        suppressed.Add(candidate);
                    }
                }
            }

            // Resolve distinct role identities, not individual evidence records. An accepted
            // role retains all of its surviving provenance, but only its strongest assignment
            // participates in exclusivity. Duplicate role evidence must never conflict with itself.
            var exclusiveRules = rules.Where(rule => rule.Kind == BrickCombinationKind.Exclusive).ToArray();
            var roleCandidates = candidates
                .Where(candidate => candidate.Behavior != BrickAssignmentBehavior.Suppress && !suppressed.Contains(candidate))
                .GroupBy(candidate => candidate.RoleId)
                .Select(group => new RoleCandidates(group))
                .ToArray();

            var effective = new List<RoleCandidates>();
            var unresolved = new List<RoleCandidates>();

            // At a given precedence, decide all surviving pairs before admitting any role.
            // A defeated role never suppresses another role. An unresolved higher-precedence
            // tie prevents an adjacent lower role from becoming an accidental fallback.
            foreach (var tier in roleCandidates.GroupBy(role => role.Strongest.Precedence).OrderByDescending(group => group.Key))
            {
                // Ordinal order is used only to make conflict diagnostics stable, never to
                // decide a winner between equal-precedence roles.
                var eligible = new List<RoleCandidates>();
                foreach (var role in tier.OrderByDescending(candidate => candidate.RoleId.Value, StringComparer.Ordinal))
                {
                    if (effective.Any(winner => HasExclusiveRule(exclusiveRules, winner, role)))
                    {
                        foreach (var assignment in role.Assignments)
                        {
                            suppressed.Add(assignment);
                        }
                        continue;
                    }

                    var blockers = unresolved.Where(other => HasExclusiveRule(exclusiveRules, other, role)).ToArray();
                    if (blockers.Length > 0)
                    {
                        foreach (var assignment in role.Assignments)
                        {
                            conflicted.Add(assignment);
                        }

                        // A blocked role is unresolved, not ordinarily suppressed. Record its
                        // dependency on the higher tie in the existing role-conflict diagnostics.
                        // Blocked roles do not themselves become blockers of still weaker roles.
                        foreach (var blocker in blockers)
                        {
                            var reason = MatchingReasons(exclusiveRules, blocker, role,
                                "Exclusive role combination.");
                            conflicts.Add(new BrickRoleConflict(blocker.Strongest, role.Strongest,
                                $"Blocked by unresolved higher-precedence exclusive role '{blocker.RoleId}'. {reason}"));
                        }
                        continue;
                    }

                    eligible.Add(role);
                }

                var tiedRoles = new HashSet<RoleCandidates>();
                for (var leftIndex = 0; leftIndex < eligible.Count; leftIndex++)
                {
                    for (var rightIndex = leftIndex + 1; rightIndex < eligible.Count; rightIndex++)
                    {
                        var left = eligible[leftIndex];
                        var right = eligible[rightIndex];
                        var reason = MatchingReasons(exclusiveRules, left, right,
                            "Exclusive role assignments have equal precedence.");
                        if (reason is null)
                        {
                            continue;
                        }

                        tiedRoles.Add(left);
                        tiedRoles.Add(right);
                        conflicts.Add(new BrickRoleConflict(left.Strongest, right.Strongest, reason));
                    }
                }

                foreach (var role in eligible)
                {
                    if (tiedRoles.Contains(role))
                    {
                        foreach (var assignment in role.Assignments)
                        {
                            conflicted.Add(assignment);
                        }
                        unresolved.Add(role);
                    }
                    else
                    {
                        effective.Add(role);
                    }
                }
            }

            var applied = candidates
                .Where(candidate => candidate.Behavior != BrickAssignmentBehavior.Suppress)
                .Where(candidate => !suppressed.Contains(candidate))
                .Where(candidate => !conflicted.Contains(candidate))
                .ToArray();

            return new BrickResolvedRoles(element, candidates, applied, suppressed.ToArray(), conflicts);
        }

        /// <summary>
        /// Finds violations for incompatible effective role combinations.
        /// </summary>
        /// <param name="resolvedRoles">The resolved role state to inspect.</param>
        /// <param name="combinationRules">Combination rules that mark role pairs as incompatible.</param>
        /// <returns>Role-combination violations for incompatible effective role pairs.</returns>
        public static IEnumerable<BrickViolation> FindCombinationViolations(
            BrickResolvedRoles resolvedRoles,
            IEnumerable<BrickRoleCombinationRule> combinationRules)
        {
            if (resolvedRoles is null)
            {
                yield break;
            }

            var rules = (combinationRules ?? Enumerable.Empty<BrickRoleCombinationRule>())
                .Where(rule => rule.Kind == BrickCombinationKind.Incompatible)
                .OrderBy(rule => rule.Name, StringComparer.Ordinal)
                .ThenBy(rule => rule.Reason, StringComparer.Ordinal)
                .ThenBy(rule => rule.LeftRoles.Pattern, StringComparer.Ordinal)
                .ThenBy(rule => rule.RightRoles.Pattern, StringComparer.Ordinal)
                .ToArray();

            // Incompatibility is symmetric. Canonicalise only the diagnostic projection;
            // the effective assignments and their provenance keep their existing ordering.
            var roles = resolvedRoles.EffectiveRoles.OrderBy(role => role.Value, StringComparer.Ordinal).ToArray();
            for (var leftIndex = 0; leftIndex < roles.Length; leftIndex++)
            {
                for (var rightIndex = leftIndex + 1; rightIndex < roles.Length; rightIndex++)
                {
                    var left = roles[leftIndex];
                    var right = roles[rightIndex];
                    foreach (var rule in rules.Where(rule => rule.Matches(left, right)))
                    {
                        yield return new BrickViolation(
                            BrickViolationKind.RoleCombination,
                            resolvedRoles.Element,
                            FormatCombinationViolation(rule, left, right),
                            BrickSeverity.Warning,
                            BrickViolationState.Active,
                            ResolveRuleId(rule),
                            ruleName: rule.Name,
                            resolvedSourceRoles: new[] { left, right });
                    }
                }
            }
        }

        /// <summary>
        /// Finds violations for role assignments that could not be resolved by precedence.
        /// </summary>
        /// <param name="resolvedRoles">The resolved role state to inspect.</param>
        /// <returns>Role-resolution violations for unresolved conflicts.</returns>
        public static IEnumerable<BrickViolation> FindResolutionViolations(BrickResolvedRoles resolvedRoles)
        {
            if (resolvedRoles is null)
            {
                yield break;
            }

            foreach (var conflict in resolvedRoles.Conflicts)
            {
                yield return new BrickViolation(
                    BrickViolationKind.RoleResolution,
                    resolvedRoles.Element,
                    FormatResolutionViolation(conflict),
                    BrickSeverity.Warning,
                    BrickViolationState.Active,
                    resolvedSourceRoles: new[] { conflict.FirstAssignment.RoleId, conflict.SecondAssignment.RoleId });
            }
        }

        private static bool HasExclusiveRule(BrickRoleCombinationRule[] rules, RoleCandidates left, RoleCandidates right) =>
            rules.Any(rule => rule.Matches(left.RoleId, right.RoleId));

        private static string MatchingReasons(BrickRoleCombinationRule[] rules, RoleCandidates left, RoleCandidates right, string fallback)
        {
            var reasons = rules.Where(rule => rule.Matches(left.RoleId, right.RoleId))
                .Select(rule =>
                {
                    var reason = string.IsNullOrWhiteSpace(rule.Reason) ? fallback : rule.Reason;
                    return string.IsNullOrWhiteSpace(rule.Name) ? reason : $"{rule.Name}: {reason}";
                })
                .Distinct(StringComparer.Ordinal)
                .OrderBy(reason => reason, StringComparer.Ordinal)
                .ToArray();

            return reasons.Length == 0 ? null : string.Join("; ", reasons);
        }

        private sealed class RoleCandidates
        {
            public RoleCandidates(IEnumerable<BrickRoleAssignment> assignments)
            {
                Assignments = assignments.ToArray();
                // Stable representative for diagnostics, not a tie-break between roles.
                Strongest = Assignments
                    .OrderByDescending(assignment => assignment.Precedence)
                    .ThenBy(assignment => assignment.Mode)
                    .ThenBy(assignment => assignment.Source)
                    .ThenBy(assignment => assignment.Selector.Kind)
                    .ThenBy(assignment => assignment.Selector.Pattern, StringComparer.Ordinal)
                    .ThenBy(assignment => assignment.Selector.AssemblyName, StringComparer.Ordinal)
                    .ThenBy(assignment => assignment.Reason, StringComparer.Ordinal)
                    .First();
            }

            public BrickRoleAssignment[] Assignments { get; }
            public BrickRoleAssignment Strongest { get; }
            public RoleId RoleId => Strongest.RoleId;
        }

        private static string FormatCombinationViolation(BrickRoleCombinationRule rule, RoleId left, RoleId right)
        {
            var reason = string.IsNullOrWhiteSpace(rule.Reason) ? "Role combination is incompatible." : rule.Reason;
            return $"Role combination '{left}' + '{right}' violates '{rule.Name}'. {reason}";
        }

        private static RuleId? ResolveRuleId(BrickRoleCombinationRule rule) =>
            string.IsNullOrWhiteSpace(rule.Name) ? (RuleId?)null : RuleId.From(rule.Name);

        private static string FormatResolutionViolation(BrickRoleConflict conflict) =>
            $"Role assignments '{conflict.FirstAssignment.RoleId}' and '{conflict.SecondAssignment.RoleId}' could not be resolved. {conflict.Reason}";
    }
}
