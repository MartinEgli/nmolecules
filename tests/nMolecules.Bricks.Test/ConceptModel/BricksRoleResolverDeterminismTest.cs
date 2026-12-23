using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace NMolecules.Bricks.Test
{
    public class BricksRoleResolverDeterminismTest
    {
        [Fact]
        public void OverlappingExclusivityOnlyLetsEffectiveRolesSuppressWeakerRoles()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Namespace);
            var c = Assignment("C", BrickAssignmentSpecificity.Assembly);
            var rules = new[] { Exclusive("A", "B"), Exclusive("B", "C") };

            foreach (var order in Permutations(new[] { a, b, c }))
            foreach (var ruleOrder in Permutations(rules))
            {
                var result = Resolve(order, ruleOrder);
                Assert.Equal(new[] { "A", "C" }, Roles(result));
                Assert.Equal(new[] { b }, result.SuppressedAssignments);
                Assert.Empty(result.Conflicts);
                Assert.Equal(order, result.CandidateAssignments);
            }
        }

        [Fact]
        public void StrongestRoleWinsCompleteExclusiveClique()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Namespace);
            var c = Assignment("C", BrickAssignmentSpecificity.Assembly);
            var rules = new[] { Exclusive("A", "B"), Exclusive("B", "C"), Exclusive("A", "C") };

            foreach (var order in Permutations(new[] { a, b, c }))
            {
                var result = Resolve(order, rules);
                Assert.Equal(new[] { "A" }, Roles(result));
                Assert.Equal(new[] { "B", "C" }, result.SuppressedAssignments.Select(x => x.RoleId.Value).OrderBy(x => x, StringComparer.Ordinal));
                Assert.Empty(result.Conflicts);
            }
        }

        [Fact]
        public void EqualExclusiveRolesDoNotChooseWinnerOrPermitAdjacentLowerFallback()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Element);
            var c = Assignment("C", BrickAssignmentSpecificity.Namespace);
            var d = Assignment("D", BrickAssignmentSpecificity.Assembly);
            var rules = new[] { Exclusive("A", "B"), Exclusive("B", "C"), Exclusive("C", "D") };
            string[] expectedTrace = null;

            foreach (var order in Permutations(new[] { a, b, c, d }))
            foreach (var ruleOrder in Permutations(rules))
            {
                var result = Resolve(order, ruleOrder);
                Assert.Equal(new[] { "D" }, Roles(result));
                Assert.Empty(result.SuppressedAssignments);
                Assert.Equal(2, result.Conflicts.Count);
                Assert.Contains(result.Conflicts, x => x.Reason.Contains("unresolved", StringComparison.OrdinalIgnoreCase));
                var trace = BrickRoleResolver.FindResolutionViolations(result).Select(x => x.Message).ToArray();
                Assert.Equal(2, trace.Length);
                expectedTrace ??= trace;
                Assert.Equal(expectedTrace, trace);
            }
        }

        [Fact]
        public void EqualConflictOfAlreadyDefeatedRolesDoesNotCreateFalseConflict()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Namespace);
            var c = Assignment("C", BrickAssignmentSpecificity.Namespace);
            var rules = new[] { Exclusive("A", "B"), Exclusive("B", "C") };

            foreach (var order in Permutations(new[] { a, b, c }))
            {
                var result = Resolve(order, rules);
                Assert.Equal(new[] { "A", "C" }, Roles(result));
                Assert.Empty(result.Conflicts);
                Assert.Equal(new[] { b }, result.SuppressedAssignments);
            }
        }

        [Fact]
        public void DuplicateRoleProvenanceDoesNotSelfConflictUnderWildcardExclusivity()
        {
            var strongest = Assignment("Business.Sales", BrickAssignmentSpecificity.Element);
            var duplicate = Assignment("Business.Sales", BrickAssignmentSpecificity.Namespace);
            var weakerOther = Assignment("Business.Support", BrickAssignmentSpecificity.Namespace);
            var rule = Exclusive("Business.*", "Business.*");

            foreach (var order in Permutations(new[] { strongest, duplicate, weakerOther }))
            {
                var result = Resolve(order, new[] { rule });
                Assert.Equal(new[] { "Business.Sales" }, Roles(result));
                Assert.Contains(strongest, result.AppliedAssignments);
                Assert.Contains(duplicate, result.AppliedAssignments);
                Assert.Equal(new[] { weakerOther }, result.SuppressedAssignments);
                Assert.Empty(result.Conflicts);
            }
        }

        [Fact]
        public void AllProvenanceOfDefeatedRoleIsInactiveAndCannotReappear()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Namespace);
            var weakB = Assignment("B", BrickAssignmentSpecificity.Assembly);
            var c = Assignment("C", BrickAssignmentSpecificity.Assembly);
            var rules = new[] { Exclusive("A", "B"), Exclusive("B", "C") };

            foreach (var order in Permutations(new[] { a, b, weakB, c }))
            {
                var result = Resolve(order, rules);
                Assert.Equal(new[] { "A", "C" }, Roles(result));
                Assert.Contains(b, result.SuppressedAssignments);
                Assert.Contains(weakB, result.SuppressedAssignments);
                Assert.Empty(result.Conflicts);
            }
        }

        [Fact]
        public void ExplicitSuppressionPrecedesExclusivityAndNeverAffectsAnotherRole()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Namespace);
            var c = Assignment("C", BrickAssignmentSpecificity.Assembly);
            var suppressA = Assignment("A", BrickAssignmentSpecificity.Element, BrickAssignmentBehavior.Suppress);
            var weakSuppressB = Assignment("B", BrickAssignmentSpecificity.Assembly, BrickAssignmentBehavior.Suppress);
            var rules = new[] { Exclusive("A", "B"), Exclusive("B", "C") };

            foreach (var order in Permutations(new[] { a, b, c, suppressA, weakSuppressB }))
            {
                var result = Resolve(order, rules);
                Assert.Equal(new[] { "B" }, Roles(result));
                Assert.Contains(a, result.SuppressedAssignments);
                Assert.Contains(c, result.SuppressedAssignments);
                Assert.Empty(result.Conflicts);
            }
        }

        [Fact]
        public void ConflictTraceIsStableForMultipleMatchingRulesAndDuplicateEvidence()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Element);
            var a2 = Assignment("A", BrickAssignmentSpecificity.Element);
            var first = new BrickRoleCombinationRule("alpha", BrickRoleSelector.From("A"), BrickRoleSelector.From("B"), BrickCombinationKind.Exclusive, "first reason");
            var second = new BrickRoleCombinationRule("omega", BrickRoleSelector.From("A"), BrickRoleSelector.From("B"), BrickCombinationKind.Exclusive, "second reason");
            string expected = null;
            foreach (var order in Permutations(new[] { a, a2, b }))
            foreach (var ruleOrder in Permutations(new[] { first, second, first }))
            {
                var result = Resolve(order, ruleOrder);
                Assert.Empty(result.EffectiveRoles);
                Assert.Empty(result.SuppressedAssignments);
                var conflict = Assert.Single(result.Conflicts);
                Assert.Contains("alpha: first reason", conflict.Reason);
                Assert.Contains("omega: second reason", conflict.Reason);
                Assert.Equal(1, conflict.Reason.Split(new[] { "alpha: first reason" }, StringSplitOptions.None).Length - 1);
                var message = Assert.Single(BrickRoleResolver.FindResolutionViolations(result)).Message;
                expected ??= message;
                Assert.Equal(expected, message);
            }
        }

        [Fact]
        public void IncompatibilityIsCheckedOnlyForEffectiveRoles()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Namespace);
            var c = Assignment("C", BrickAssignmentSpecificity.Assembly);
            var incompatibleHidden = new BrickRoleCombinationRule("hidden", BrickRoleSelector.From("B"), BrickRoleSelector.From("C"), BrickCombinationKind.Incompatible);
            var incompatibleVisible = new BrickRoleCombinationRule("visible", BrickRoleSelector.From("A"), BrickRoleSelector.From("C"), BrickCombinationKind.Incompatible);
            var result = Resolve(new[] { b, c, a }, new[] { Exclusive("A", "B"), incompatibleHidden, incompatibleVisible });
            Assert.Equal(new[] { "A", "C" }, Roles(result));
            var violation = Assert.Single(BrickRoleResolver.FindCombinationViolations(result, new[] { incompatibleHidden, incompatibleVisible }));
            Assert.Equal("visible", violation.RuleName);
        }

        [Fact]
        public void IncompatibleWarningIsCanonicalWithoutReorderingAppliedProvenance()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Namespace);
            var rule = new BrickRoleCombinationRule("warning", BrickRoleSelector.From("B"), BrickRoleSelector.From("A"), BrickCombinationKind.Incompatible, "Review both roles.");
            string expectedMessage = null;
            foreach (var order in Permutations(new[] { a, b }))
            {
                var result = Resolve(order, new[] { rule });
                Assert.Equal(order, result.CandidateAssignments);
                Assert.Equal(order, result.AppliedAssignments);
                Assert.Empty(result.SuppressedAssignments);
                var violation = Assert.Single(BrickRoleResolver.FindCombinationViolations(result, new[] { rule }));
                Assert.Equal(new[] { RoleId.From("A"), RoleId.From("B") }, violation.ResolvedSourceRoles);
                Assert.Equal(BrickViolationKind.RoleCombination, violation.Kind);
                Assert.Equal(BrickSeverity.Warning, violation.Severity);
                Assert.Equal(BrickViolationState.Active, violation.State);
                expectedMessage ??= violation.Message;
                Assert.Equal(expectedMessage, violation.Message);
            }
        }

        [Fact]
        public void MultipleIncompatibleWarningsHaveStablePairsAndRuleReasonsAcrossPermutations()
        {
            var a = Assignment("A", BrickAssignmentSpecificity.Element);
            var b = Assignment("B", BrickAssignmentSpecificity.Element);
            var c = Assignment("C", BrickAssignmentSpecificity.Element);
            var rules = new[]
            {
                new BrickRoleCombinationRule("zeta", BrickRoleSelector.From("*"), BrickRoleSelector.From("*"), BrickCombinationKind.Incompatible, "general warning"),
                new BrickRoleCombinationRule("alpha", BrickRoleSelector.From("B"), BrickRoleSelector.From("A"), BrickCombinationKind.Incompatible, "second reason"),
                new BrickRoleCombinationRule("alpha", BrickRoleSelector.From("A"), BrickRoleSelector.From("B"), BrickCombinationKind.Incompatible, "first reason")
            };
            string[] expectedMessages = null;

            foreach (var order in Permutations(new[] { a, b, c }))
            foreach (var ruleOrder in Permutations(rules))
            {
                var result = Resolve(order, ruleOrder);
                Assert.Equal(order, result.AppliedAssignments);
                Assert.Empty(result.Conflicts);
                var warnings = BrickRoleResolver.FindCombinationViolations(result, ruleOrder).ToArray();
                Assert.Equal(5, warnings.Length);
                Assert.Equal(new[] { "alpha", "alpha", "zeta", "zeta", "zeta" }, warnings.Select(warning => warning.RuleName));
                Assert.Contains("first reason", warnings[0].Message);
                Assert.Contains("second reason", warnings[1].Message);
                Assert.All(warnings.Take(3), warning => Assert.Equal(new[] { RoleId.From("A"), RoleId.From("B") }, warning.ResolvedSourceRoles));
                Assert.Equal(new[] { RoleId.From("A"), RoleId.From("C") }, warnings[3].ResolvedSourceRoles);
                Assert.Equal(new[] { RoleId.From("B"), RoleId.From("C") }, warnings[4].ResolvedSourceRoles);
                var messages = warnings.Select(warning => warning.Message).ToArray();
                expectedMessages ??= messages;
                Assert.Equal(expectedMessages, messages);
            }
        }

        private static BrickResolvedRoles Resolve(IEnumerable<BrickRoleAssignment> assignments, IEnumerable<BrickRoleCombinationRule> rules) =>
            BrickRoleResolver.Resolve(new BrickElement(BrickElementId.From("type:Example"), BrickElementKind.Type, "Example"), assignments, rules);

        private static string[] Roles(BrickResolvedRoles result) =>
            result.EffectiveRoles.Select(x => x.Value).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        private static BrickRoleAssignment Assignment(string role, BrickAssignmentSpecificity specificity, BrickAssignmentBehavior behavior = BrickAssignmentBehavior.Apply) =>
            new BrickRoleAssignment(new BrickElementSelector(BrickElementKind.Type, "*"), RoleId.From(role), BrickAssignmentMode.DirectAttribute,
                BrickAssignmentSource.SourceAttribute, new BrickAssignmentPrecedence(specificity, BrickAssignmentAuthority.Direct), behavior);

        private static BrickRoleCombinationRule Exclusive(string left, string right) =>
            new BrickRoleCombinationRule(left + "-" + right, BrickRoleSelector.From(left), BrickRoleSelector.From(right), BrickCombinationKind.Exclusive);

        private static IEnumerable<T[]> Permutations<T>(T[] input)
        {
            if (input.Length == 0)
            {
                yield return Array.Empty<T>();
                yield break;
            }

            for (var i = 0; i < input.Length; i++)
            foreach (var rest in Permutations(input.Where((_, index) => index != i).ToArray()))
                yield return new[] { input[i] }.Concat(rest).ToArray();
        }
    }
}
