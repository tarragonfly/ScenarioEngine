using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioProjectValidatorTests
    {
        [Test]
        public void ValidateCycles_ReportsEachCycleOnce()
        {
            var result = new ScenarioValidationResult();
            var references = new List<ScenarioReference>
            {
                Edge("FixA", "FixB"),
                Edge("FixB", "FixA"),
                Edge("FixC", "FixC"),
            };

            ScenarioProjectValidator.ValidateCycles(result, references);

            List<string> messages = Messages(result, "SCN-CYCLE");
            string joined = string.Join("\n", messages);
            Assert.That(messages, Has.Count.EqualTo(2));
            Assert.That(joined, Does.Contain("FixA -> FixB -> FixA"));
            Assert.That(joined, Does.Contain("FixC -> FixC"));
        }

        [Test]
        public void ValidateCycles_ProductionScaleDenseGraph_CompletesWithBoundedReports()
        {
            var references = new List<ScenarioReference>();
            for (int index = 0; index < 80; index++)
            {
                for (int step = 1; step <= 4; step++)
                    references.Add(Edge($"Fix{index:D3}", $"Fix{(index + step) % 80:D3}"));
            }

            var result = new ScenarioValidationResult();
            ScenarioProjectValidator.ValidateCycles(result, references);

            List<string> messages = Messages(result, "SCN-CYCLE");
            Assert.That(messages, Is.Not.Empty, "A cyclic reference graph must still report cycles.");
            Assert.That(messages.Count, Is.LessThanOrEqualTo(references.Count),
                "Cycle reports must stay bounded by the graph size, not by the number of cycle paths.");
        }

        [TestCase(true, "nest")]
        [TestCase(false, "goto")]
        public void ValidateCommands_ChoiceTargets_AreNestEdgesOnlyWhenTheChoiceNests(bool nestsTarget, string expectedEdgeKind)
        {
            CommandChoice choice = new CommandChoice { NestsTarget = nestsTarget, Choices = new List<ChoiceEntry>
            {
                new ChoiceEntry { Label = "Left", TargetType = ScenarioTargetType.TextScenario, TextScenarioId = "LeftRoom" },
            } };
            ScenarioValidationResult result = new ScenarioValidationResult();
            ScenarioValidationPass pass = new ScenarioValidationPass("test", "test.scn", result,
                result.References, new Dictionary<string, VariableType>(), new ScenarioCastFacts());

            ScenarioProjectValidator.ValidateCommands(pass, new CommandBase[] { choice }, null);

            Assert.That(result.References.ConvertAll(reference => reference.EdgeKind), Is.EqualTo(new[] { expectedEdgeKind }));
        }

        [Test]
        public void ContainsTarget_OnlyMatchesTheExactCaseTheRuntimeLooksUp()
        {
            ScenarioProjectInputs inputs = new ScenarioProjectInputs();
            inputs.KnownIds["Market"] = ScenarioSourceKind.TextScenario;

            Assert.That(inputs.ContainsTarget("Market", "text"), Is.True);
            Assert.That(inputs.ContainsTarget("market", "text"), Is.False, "@goto market fails at runtime when only Market exists.");
            Assert.That(inputs.ContainsTarget("market", "text", "Market", ScenarioSourceKind.TextScenario), Is.False,
                "A scenario pointing at itself needs the exact case too.");
        }

        private static ScenarioReference Edge(string sourceId, string targetId)
        {
            return new ScenarioReference { SourceId = sourceId, TargetId = targetId, EdgeKind = "goto" };
        }

        private static List<string> Messages(ScenarioValidationResult result, string code)
        {
            var messages = new List<string>();
            for (int diagnosticIndex = 0; diagnosticIndex < result.Diagnostics.Count; diagnosticIndex++)
            {
                ScenarioDiagnostic diagnostic = result.Diagnostics[diagnosticIndex];
                if (string.Equals(diagnostic.Code, code, System.StringComparison.Ordinal))
                    messages.Add(diagnostic.Message);
            }

            return messages;
        }

        [Test]
        public void ScenarioProjectIndex_UsesValidationReferencesAndExplicitSchema()
        {
            ScenarioProjectIndex index = ScenarioProjectIndex.Refresh();

            Assert.That(index.Entries, Is.Not.Empty);
            Assert.That(index.References, Is.Not.Empty);
            Assert.That(index.VariableSchema, Is.Not.Empty);
            Assert.That(ScenarioDebugSettings.BuildBlackboardKeyChoices(), Is.Not.Empty);
            Assert.That(ScenarioDebugSettings.ScanTextScenarioKeys(), Is.Not.Null);
        }

        [Test]
        public void ScenarioCommandCatalog_DiscoversProjectKeywordCommands()
        {
            bool foundProbe = false;
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                ScenarioCommandDescriptor descriptor = descriptors[descriptorIndex];
                if (!string.Equals(descriptor.Keyword, "keywordprobe", System.StringComparison.OrdinalIgnoreCase)) continue;
                foundProbe = true;
                Assert.That(descriptor.MenuPath, Is.EqualTo("Tests/Keyword Probe"));
                Assert.That(descriptor.TextArguments.Exists(argument => argument.Name == "target"), Is.True);
            }

            Assert.That(foundProbe, Is.True);
        }

    }

    [Serializable]
    [ScenarioCommand("Tests/Keyword Probe")]
    [ScenarioKeyword("keywordprobe")]
    public sealed class KeywordProbeCommand : CommandBase
    {
        [ScenarioKeywordAlias("target", Order = 0)]
        public string Target;

        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Skip;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct) => UniTask.CompletedTask;
    }
}