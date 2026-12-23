using System;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace NMolecules.Bricks.Test
{
    public class BricksPolicyInputValidityTest
    {
        private const string ValidJson = @"{""schema"":""NMolecules.Bricks.Policy/1.0"",""policy"":{""id"":""Policy"",""defaultDecision"":""Deny"",""enforcement"":""Enforce"",""rules"":[{""ruleId"":""BRK-1"",""sourceRole"":""Source"",""targetRole"":""Target"",""decision"":""Deny"",""scope"":""Type"",""severity"":""Error""}]}}";

        [Theory]
        [InlineData("\"decision\":\"Deny\"", "\"decision\":\"999\"")]
        [InlineData("\"defaultDecision\":\"Deny\"", "\"defaultDecision\":\"999\"")]
        [InlineData("\"enforcement\":\"Enforce\"", "\"enforcement\":\"999\"")]
        [InlineData("\"scope\":\"Type\"", "\"scope\":\"999\"")]
        [InlineData("\"severity\":\"Error\"", "\"severity\":\"999\"")]
        [InlineData("\"decision\":\"Deny\"", "\"decision\":\"Allow,Deny\"")]
        [InlineData("\"ruleId\":\"BRK-1\"", "\"ruleId\":\"\"")]
        [InlineData("\"ruleId\":\"BRK-1\"", "\"ruleId\":\"  \"")]
        [InlineData("\"ruleId\":\"BRK-1\"", "\"ruleId\":null")]
        [InlineData("\"sourceRole\":\"Source\"", "\"sourceRole\":\"\"")]
        [InlineData("\"targetRole\":\"Target\"", "\"targetRole\":null")]
        [InlineData("\"NMolecules.Bricks.Policy/1.0\"", "\"NMolecules.Bricks.Policy/999\"")]
        public void JsonPolicyRejectsInvalidInputBeforeItCanEnforce(string valid, string invalid)
        {
            var json = ValidJson.Replace(valid, invalid);
            Assert.NotEqual(ValidJson, json);
            Assert.Throws<ArgumentException>(() => BrickPolicyJsonSerializer.Deserialize(json));
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"schema\":\"NMolecules.Bricks.Policy/1.0\",\"policy\":null}")]
        [InlineData("{\"schema\":\"NMolecules.Bricks.Policy/1.0\",\"policy\":{\"id\":\"P\",\"defaultDecision\":\"Deny\",\"enforcement\":\"Enforce\",\"rules\":[null]}}")]
        [InlineData("{\"schema\":\"NMolecules.Bricks.Policy/1.0\",\"policy\":{\"id\":\"P\",\"defaultDecision\":\"Deny\",\"enforcement\":\"Enforce\",\"externalAssignments\":[{}]}}")]
        public void JsonPolicyRejectsMissingObjectStructure(string json) =>
            Assert.Throws<ArgumentException>(() => BrickPolicyJsonSerializer.Deserialize(json));

        [Theory]
        [InlineData("default")]
        [InlineData("enforcement")]
        [InlineData("decision")]
        [InlineData("scope")]
        [InlineData("severity")]
        [InlineData("ruleId")]
        [InlineData("sourceRole")]
        [InlineData("targetRole")]
        public void TypedPolicyCannotBypassValidationOrEnforcement(string invalidField)
        {
            var policy = Policy(invalidField);
            var errors = BrickPolicyDocumentValidator.Validate(new BrickPolicyDocument(policy));
            Assert.Contains(errors, issue => issue.Severity == BrickSeverity.Error && issue.RuleId == BrickPolicyDocumentValidator.InvalidPolicyInputRuleId);
            var exception = Assert.Throws<ArgumentException>(() => BrickRuleEvaluator.Evaluate(policy, null, null));
            Assert.Contains("Invalid policy", exception.Message);
            Assert.Contains(BrickPolicyDocumentValidator.InvalidPolicyInputRuleId.Value, exception.Message);
        }

        [Theory]
        [InlineData("{")]
        [InlineData("{\"schema\": 1}")]
        public void MalformedJsonSyntaxOrTypeReportsJsonException(string json) =>
            Assert.Throws<JsonException>(() => BrickPolicyJsonSerializer.Deserialize(json));

        [Fact]
        public void DisabledPolicyDoesNotHideInvalidRule()
        {
            var invalid = Policy("ruleId");
            var disabled = new BrickPolicy(invalid.Id, invalid.Name, null, invalid.Rules,
                BrickPermissionDefault.Allow, BrickEnforcementMode.Disabled);
            Assert.Throws<ArgumentException>(() => BrickRuleEvaluator.Evaluate(disabled, null, null));
        }

        [Fact]
        public void ExistingValidEnumNamesAndDefinedNumericValuesStillDeserialize()
        {
            Assert.Empty(BrickPolicyDocumentValidator.Validate(BrickPolicyJsonSerializer.Deserialize(ValidJson)));
            var numeric = ValidJson.Replace("\"decision\":\"Deny\"", "\"decision\":\"1\"");
            Assert.Equal(BrickDecision.Deny, BrickPolicyJsonSerializer.Deserialize(numeric).Policy.Rules.Single().Decision);
        }

        [Theory]
        [InlineData("\"decision\":\"Deny\"", "\"decision\":\"Deny\",\"Decision\":\"Allow\"")]
        [InlineData("\"decision\":\"Deny\"", "\"Decision\":\"Allow\",\"decision\":\"Deny\"")]
        [InlineData("\"decision\":\"Deny\"", "\"decision\":\"999\",\"Decision\":\"Allow\"")]
        [InlineData("\"decision\":\"Deny\"", "\"decision\":\"Deny\",\"decision\":\"Allow\"")]
        [InlineData("\"schema\":\"NMolecules.Bricks.Policy/1.0\"", "\"Schema\":\"invalid\",\"schema\":\"NMolecules.Bricks.Policy/1.0\"")]
        [InlineData("\"rules\":", "\"imports\":[{\"id\":\"One\",\"ID\":\"Two\",\"mode\":\"Import\"}],\"rules\":")]
        [InlineData("\"rules\":", "\"aliases\":[{\"name\":\"Alias\",\"selector\":{\"kind\":\"Type\",\"pattern\":\"A\",\"Pattern\":\"B\"},\"canonicalRoleId\":\"Source\",\"precedence\":{\"specificity\":\"Element\",\"authority\":\"Alias\"},\"behavior\":\"Apply\"}],\"rules\":")]
        public void DuplicatePropertiesCannotMaskAnEarlierPolicyValue(string before, string after)
        {
            var json = ValidJson.Replace(before, after);
            Assert.NotEqual(ValidJson, json);
            var ex = Assert.Throws<ArgumentException>(() => BrickPolicyJsonSerializer.Deserialize(json));
            Assert.Contains(BrickPolicyDocumentValidator.InvalidPolicyInputRuleId.Value, ex.Message);
            Assert.Contains("Duplicate JSON property", ex.Message);
        }

        [Fact]
        public void UniqueCaseInsensitiveLegacyPropertyNamesRemainSupported()
        {
            var json = ValidJson.Replace("\"decision\"", "\"DECISION\"").Replace("\"schema\"", "\"SCHEMA\"");
            Assert.Equal(BrickDecision.Deny, BrickPolicyJsonSerializer.Deserialize(json).Policy.Rules.Single().Decision);
        }

        private static BrickPolicy Policy(string invalidField) => new BrickPolicy(
            BrickPolicyId.From("P"), "Policy", null,
            new[] { new BrickRule(RuleId.From(invalidField == "ruleId" ? " " : "BRK-1"), "rule",
                RoleId.From(invalidField == "sourceRole" ? "" : "Source"), RoleId.From(invalidField == "targetRole" ? null : "Target"),
                invalidField == "decision" ? (BrickDecision)999 : BrickDecision.Deny,
                invalidField == "scope" ? (BrickScope)999 : BrickScope.Type,
                invalidField == "severity" ? (BrickSeverity)999 : BrickSeverity.Error) },
            invalidField == "default" ? (BrickPermissionDefault)999 : BrickPermissionDefault.Deny,
            invalidField == "enforcement" ? (BrickEnforcementMode)999 : BrickEnforcementMode.Enforce);
    }
}
