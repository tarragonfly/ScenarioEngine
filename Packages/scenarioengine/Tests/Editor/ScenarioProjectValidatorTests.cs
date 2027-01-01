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
        public void ValidateNesting_ReportsEachCycleWithANestEdgeOnce()
        {
            var result = new ScenarioValidationResult();
            var references = new List<ScenarioReference>
            {
                Edge("FixA", "FixB", "nest"),
                Edge("FixB", "FixA", "nest"),
                Edge("FixC", "FixC", "nest"),
            };

            ScenarioProjectValidator.ValidateNesting(result, references);

            List<string> messages = Messages(result, "SCN-CYCLE");
            string joined = string.Join("\n", messages);
            Assert.That(messages, Has.Count.EqualTo(2));
            Assert.That(joined, Does.Contain("FixA -> FixB -> FixA"));
            Assert.That(joined, Does.Contain("FixC -> FixC"));
        }

        [Test]
        public void ValidateNesting_AcceptsCyclesMadeOnlyOfGoToEdges()
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            List<ScenarioReference> references = new List<ScenarioReference>
            {
                Edge("FixHub", "FixTopic", "goto"),
                Edge("FixTopic", "FixHub", "goto"),
                Edge("FixHub", "FixShop", "goto"),
                Edge("FixShop", "FixTill", "goto"),
                Edge("FixTill", "FixHub", "goto"),
                Edge("FixDay", "FixDay", "goto"),
                Edge("FixTopic", "FixAside", "nest"),
            };

            ScenarioProjectValidator.ValidateNesting(result, references);

            Assert.That(result.Diagnostics, Is.Empty);
        }

        [Test]
        public void ValidateNesting_FindsANestCycleThatSharesItsScenariosWithAGoToCycle()
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            List<ScenarioReference> references = new List<ScenarioReference>
            {
                Edge("FixHub", "FixTopic", "goto"),
                Edge("FixTopic", "FixHub", "goto"),
                Edge("FixHub", "FixShop", "goto"),
                Edge("FixShop", "FixTopic", "nest"),
                Edge("FixShop", "FixHub", "goto"),
            };

            ScenarioProjectValidator.ValidateNesting(result, references);

            Assert.That(Messages(result, "SCN-CYCLE"), Is.EqualTo(new[]
            {
                "Scenario cycle detected: FixHub -> FixShop -> FixTopic -> FixHub. 'FixShop' nests 'FixTopic', and only go-to, branch and choice jumps can form a cycle.",
            }));
        }

        [Test, MaxTime(2000)]
        public void ValidateNesting_ReportsThousandsOfNestsOfOneScenarioThatGoesBackWithoutALongWait()
        {
            const int topicCount = 6000;
            ScenarioValidationResult result = new ScenarioValidationResult();
            List<ScenarioReference> references = new List<ScenarioReference> { Edge("FixTip", "FixHub", "goto") };
            for (int index = 0; index < topicCount; index++)
            {
                references.Add(Edge("FixHub", $"FixTopic{index:D4}", "goto"));
                references.Add(Edge($"FixTopic{index:D4}", "FixTip", "nest"));
            }

            ScenarioProjectValidator.ValidateNesting(result, references);

            Assert.That(Messages(result, "SCN-CYCLE"), Has.Count.EqualTo(topicCount));
        }

        [TestCase(32, 0)]
        [TestCase(33, 1)]
        public void ValidateNesting_ReportsANestChainDeeperThanTheLimit(int nestEdgeCount, int expectedReports)
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            List<ScenarioReference> references = new List<ScenarioReference>();
            for (int index = 0; index < nestEdgeCount; index++) references.Add(Edge($"Fix{index:D3}", $"Fix{index + 1:D3}", "nest"));

            ScenarioProjectValidator.ValidateNesting(result, references);

            Assert.That(Messages(result, "SCN-NESTING-DEPTH"), Has.Count.EqualTo(expectedReports));
            Assert.That(Messages(result, "SCN-CYCLE"), Is.Empty);
        }

        [Test]
        public void ValidateNesting_ProductionScaleDenseGraph_CompletesWithBoundedReports()
        {
            var references = new List<ScenarioReference>();
            for (int index = 0; index < 80; index++)
            {
                for (int step = 1; step <= 4; step++)
                    references.Add(Edge($"Fix{index:D3}", $"Fix{(index + step) % 80:D3}", step % 2 == 0 ? "nest" : "goto"));
            }

            var result = new ScenarioValidationResult();
            ScenarioProjectValidator.ValidateNesting(result, references);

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

        private static ScenarioReference Edge(string sourceId, string targetId, string edgeKind)
        {
            return new ScenarioReference
            {
                SourceId = sourceId,
                TargetId = targetId,
                EdgeKind = edgeKind,
                Location = new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, "SCN-TARGET", string.Empty, sourceId + ".scn", 1, 0),
            };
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

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct) => UniTask.CompletedTask;
    }
}