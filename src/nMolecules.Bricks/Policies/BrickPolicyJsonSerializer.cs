using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

namespace NMolecules.Bricks
{
    /// <summary>
/// Serializes and deserializes policy serializer documents using the stable Bricks JSON format.
/// </summary>
    public static class BrickPolicyJsonSerializer
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// Deserializes a Bricks policy document from JSON.
        /// </summary>
        /// <param name="json">The JSON policy document.</param>
        /// <returns>The deserialized policy document.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="json"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the JSON does not contain a policy document object.</exception>
        public static BrickPolicyDocument Deserialize(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            // Reject ambiguity before the case-insensitive DTO binder can overwrite a value.
            try
            {
                using (var parsed = JsonDocument.Parse(json))
                {
                    RejectDuplicateProperties(parsed.RootElement);
                }
            }
            catch (JsonException exception)
            {
                // Keep the public serializer exception contract for malformed JSON.
                throw new JsonException(exception.Message, exception.Path, exception.LineNumber, exception.BytePositionInLine, exception);
            }
            var dto = JsonSerializer.Deserialize<PolicyDocumentDto>(json, Options);
            if (dto == null)
            {
                throw new ArgumentException("Policy JSON must contain an object.", nameof(json));
            }

            var document = new BrickPolicyDocument(ToPolicy(Require(dto.Policy, "policy")), dto.Schema);
            if (!document.IsCurrentSchema)
            {
                throw new ArgumentException($"Invalid policy: {BrickPolicyDocumentValidator.UnsupportedSchemaRuleId}: Policy schema '{document.Schema}' is not supported.", nameof(json));
            }
            BrickPolicyDocumentValidator.ThrowIfInvalidInput(document.Policy, nameof(json));
            return document;
        }

        private static void RejectDuplicateProperties(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                    {
                        throw new ArgumentException($"Invalid policy: {BrickPolicyDocumentValidator.InvalidPolicyInputRuleId}: Duplicate JSON property names are not permitted (case-insensitive).", "json");
                    }
                    RejectDuplicateProperties(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    RejectDuplicateProperties(item);
                }
            }
        }

        private static BrickPolicy ToPolicy(PolicyDto dto) =>
            new BrickPolicy(
                BrickPolicyId.From(dto.Id),
                dto.Name,
                (dto.Imports ?? new ImportDto[0]).Select(value => ToImport(Require(value, "policy.imports"))),
                (dto.Rules ?? new RuleDto[0]).Select(value => ToRule(Require(value, "policy.rules"))),
                (dto.CombinationRules ?? new CombinationRuleDto[0]).Select(value => ToCombinationRule(Require(value, "policy.combinationRules"))),
                (dto.ExternalAssignments ?? new AssignmentDto[0]).Select(value => ToAssignment(Require(value, "policy.externalAssignments"))),
                (dto.Aliases ?? new AliasDto[0]).Select(value => ToAlias(Require(value, "policy.aliases"))),
                Parse<BrickPermissionDefault>(dto.DefaultDecision),
                Parse<BrickEnforcementMode>(dto.Enforcement));

        private static BrickPolicyImport ToImport(ImportDto dto) =>
            new BrickPolicyImport(BrickPolicyId.From(dto.Id), Parse<BrickPolicyImportMode>(dto.Mode));

        private static BrickRule ToRule(RuleDto dto) =>
            new BrickRule(
                RuleId.From(dto.RuleId),
                dto.Name,
                RoleId.From(dto.SourceRole),
                RoleId.From(dto.TargetRole),
                Parse<BrickDecision>(dto.Decision),
                Parse<BrickScope>(dto.Scope),
                Parse<BrickSeverity>(dto.Severity),
                dto.Priority,
                dto.Reason);

        private static BrickRoleCombinationRule ToCombinationRule(CombinationRuleDto dto) =>
            new BrickRoleCombinationRule(
                dto.Name,
                BrickRoleSelector.From(dto.LeftRole),
                BrickRoleSelector.From(dto.RightRole),
                Parse<BrickCombinationKind>(dto.Kind),
                dto.Reason);

        private static BrickRoleAssignment ToAssignment(AssignmentDto dto) =>
            new BrickRoleAssignment(
                ToSelector(Require(dto.Selector, "selector")),
                RoleId.From(dto.RoleId),
                Parse<BrickAssignmentMode>(dto.Mode),
                Parse<BrickAssignmentSource>(dto.Source),
                ToPrecedence(Require(dto.Precedence, "precedence")),
                Parse<BrickAssignmentBehavior>(dto.Behavior),
                dto.Reason);

        private static BrickAlias ToAlias(AliasDto dto) =>
            new BrickAlias(
                dto.Name,
                ToSelector(Require(dto.Selector, "selector")),
                RoleId.From(dto.CanonicalRoleId),
                ToPrecedence(Require(dto.Precedence, "precedence")),
                Parse<BrickAssignmentBehavior>(dto.Behavior),
                dto.Reason);

        private static BrickElementSelector ToSelector(SelectorDto dto) =>
            new BrickElementSelector(Parse<BrickElementKind>(dto.Kind), dto.Pattern, dto.AssemblyName);

        private static BrickAssignmentPrecedence ToPrecedence(PrecedenceDto dto) =>
            new BrickAssignmentPrecedence(
                Parse<BrickAssignmentSpecificity>(dto.Specificity),
                Parse<BrickAssignmentAuthority>(dto.Authority));

        private static T Require<T>(T value, string field) where T : class =>
            value ?? throw new ArgumentException($"Invalid policy: {BrickPolicyDocumentValidator.InvalidPolicyInputRuleId}: {field} must contain an object.", "json");

        private static TEnum Parse<TEnum>(string value) where TEnum : struct
        {
            if (string.IsNullOrWhiteSpace(value) || value.IndexOf(',') >= 0 ||
                !Enum.TryParse(value, false, out TEnum parsed) || !Enum.IsDefined(typeof(TEnum), parsed))
            {
                throw new ArgumentException($"Invalid policy: {BrickPolicyDocumentValidator.InvalidPolicyInputRuleId}: expected a defined {typeof(TEnum).Name} value.", "json");
            }
            return parsed;
        }

        private sealed class PolicyDocumentDto
        {
            public string Schema { get; set; }
            public PolicyDto Policy { get; set; }
        }

        private sealed class PolicyDto
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string DefaultDecision { get; set; }
            public string Enforcement { get; set; }
            public ImportDto[] Imports { get; set; }
            public RuleDto[] Rules { get; set; }
            public CombinationRuleDto[] CombinationRules { get; set; }
            public AssignmentDto[] ExternalAssignments { get; set; }
            public AliasDto[] Aliases { get; set; }
        }

        private sealed class ImportDto
        {
            public string Id { get; set; }
            public string Mode { get; set; }
        }

        private sealed class RuleDto
        {
            public string RuleId { get; set; }
            public string Name { get; set; }
            public string SourceRole { get; set; }
            public string TargetRole { get; set; }
            public string Decision { get; set; }
            public string Scope { get; set; }
            public string Severity { get; set; }
            public int Priority { get; set; }
            public string Reason { get; set; }
        }

        private sealed class CombinationRuleDto
        {
            public string Name { get; set; }
            public string LeftRole { get; set; }
            public string RightRole { get; set; }
            public string Kind { get; set; }
            public string Reason { get; set; }
        }

        private sealed class AssignmentDto
        {
            public SelectorDto Selector { get; set; }
            public string RoleId { get; set; }
            public string Mode { get; set; }
            public string Source { get; set; }
            public PrecedenceDto Precedence { get; set; }
            public string Behavior { get; set; }
            public string Reason { get; set; }
        }

        private sealed class AliasDto
        {
            public string Name { get; set; }
            public SelectorDto Selector { get; set; }
            public string CanonicalRoleId { get; set; }
            public PrecedenceDto Precedence { get; set; }
            public string Behavior { get; set; }
            public string Reason { get; set; }
        }

        private sealed class SelectorDto
        {
            public string Kind { get; set; }
            public string Pattern { get; set; }
            public string AssemblyName { get; set; }
        }

        private sealed class PrecedenceDto
        {
            public string Specificity { get; set; }
            public string Authority { get; set; }
        }
    }
}
