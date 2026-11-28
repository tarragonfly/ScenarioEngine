using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using UnityEngine;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioVariableCatalogTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        [Test]
        public void Validate_WholeAndDecimalNumbersWidenToFloat()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@set Affinity=1"), ("B", "@set Affinity+=0.5; Gold-=2"));

            Assert.That(result.Diagnostics, Is.Empty, string.Join("\n", result.Diagnostics));
            Assert.That(result.Inputs.InferredVariables["Affinity"], Is.EqualTo(VariableType.Float));
            Assert.That(result.Inputs.InferredVariables["Gold"], Is.EqualTo(VariableType.Int));
        }

        [Test]
        public void Validate_ConflictingTypesAreReportedAtEveryAssignmentAndLeftOutOfTheCatalog()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@set Mood=true"), ("B", "NAR: Hi\n@set Mood=3"));

            List<ScenarioDiagnostic> conflicts = result.Diagnostics.FindAll(item => item.Code == "SCN-VAR-TYPE-CONFLICT");
            Assert.That(conflicts.Select(item => item.Line), Is.EquivalentTo(new[] { 1, 2 }));
            Assert.That(conflicts[0].Message, Does.Contain("Bool").And.Contain("Int"));
            Assert.That(result.Inputs.InferredVariables.ContainsKey("Mood"), Is.False);
        }

        [Test]
        public void Validate_PresetTypeWinsAndCopiesNeedACompatibleSource()
        {
            ScenarioValidationResult result = Validate(new Dictionary<string, VariableType> { ["Gold"] = VariableType.Int },
                ("A", "@set Name='Ann'; Gold=Name"));

            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-VAR-TYPE" && item.Message.Contains("'Name' is String")),
                Is.True, string.Join("\n", result.Diagnostics));
            Assert.That(result.Inputs.InferredVariables.ContainsKey("Gold"), Is.False, "Preset variables are not inferred.");
        }

        [Test]
        public void Validate_CopyChainsResolveAndCyclesWithoutValuesAreErrors()
        {
            ScenarioValidationResult result = Validate(null,
                ("A", "@set First=Second; Second=Third; Third=2.5"),
                ("B", "@set Left=Right; Right=Left"));

            Assert.That(result.Inputs.InferredVariables["First"], Is.EqualTo(VariableType.Float));
            Assert.That(result.Diagnostics.FindAll(item => item.Code == "SCN-VAR-TYPE-UNKNOWN"), Has.Count.EqualTo(2));
            Assert.That(result.Inputs.InferredVariables.ContainsKey("Left"), Is.False);
        }

        [Test]
        public void Validate_CopiesFollowTheirSourceWhenItWidensToFloat()
        {
            ScenarioValidationResult result = Validate(new Dictionary<string, VariableType> { ["Gold"] = VariableType.Int },
                ("A", "@set A=1; B=2.5; A=B; C=A"), ("B", "@set Gold=C"));

            Assert.That(result.Inputs.InferredVariables["A"], Is.EqualTo(VariableType.Float));
            Assert.That(result.Inputs.InferredVariables["C"], Is.EqualTo(VariableType.Float),
                "C copies A after A widens, so it must widen too.");
            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-VAR-TYPE" && item.Message.Contains("'C' is Float")),
                Is.True, "A preset Int cannot take a copy whose source ends up Float.");
        }

        [Test]
        public void Validate_CaseOnlyDifferencesAreErrors()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@set HasMap=true"),
                ("B", "@branch condition:hasmap:IsTrue true:A"));

            Assert.That(result.Diagnostics.FindAll(item => item.Code == "SCN-VAR-CASE"), Has.Count.EqualTo(2));
            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-VAR-UNASSIGNED"), Is.False,
                "A case clash is reported once, not again as a never-set read.");
        }

        [Test]
        public void Validate_ReadingANeverSetVariableIsAWarningWithANearMissHint()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@set HasMap=true"),
                ("B", "@branch condition:\"HasMop:IsTrue; Planned:IsFalse\" true:A"));

            List<ScenarioDiagnostic> unassigned = result.Diagnostics.FindAll(item => item.Code == "SCN-VAR-UNASSIGNED");
            Assert.That(unassigned, Has.Count.EqualTo(2));
            Assert.That(unassigned.TrueForAll(item => item.Severity == ScenarioDiagnosticSeverity.Warning), Is.True);
            Assert.That(unassigned.Exists(item => item.Message.Contains("Did you mean 'HasMap'?")), Is.True);
            Assert.That(result.HasErrors, Is.False);
        }

        [Test]
        public void Validate_NumericConditionOnTextVariableIsAnError()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@set Route='market'"),
                ("B", "@branch condition:Route:GreaterThan:1 true:A"));

            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-CONDITION-TYPE"), Is.True);
        }

        [Test]
        public void Validate_ExpressionsGiveTheirResultType_InAnyOrder()
        {
            ScenarioValidationResult result = Validate(null,
                ("A", "@set Total = Gold + Bonus; Label = 'Lv ' + Name; Roll = random(1, 6); Count = Count + 1; Rich = Gold > 100"),
                ("B", "@set Gold = 10; Bonus += 0.5; Name = 'Ann'"));

            Assert.That(result.Diagnostics, Is.Empty, string.Join("\n", result.Diagnostics));
            Assert.That(result.Inputs.InferredVariables["Total"], Is.EqualTo(VariableType.Float));
            Assert.That(result.Inputs.InferredVariables["Label"], Is.EqualTo(VariableType.String));
            Assert.That(result.Inputs.InferredVariables["Roll"], Is.EqualTo(VariableType.Int));
            Assert.That(result.Inputs.InferredVariables["Count"], Is.EqualTo(VariableType.Int),
                "A variable that only counts itself up still gets a type.");
            Assert.That(result.Inputs.InferredVariables["Rich"], Is.EqualTo(VariableType.Bool));
        }

        [TestCase("@set Name = 'Ann'; Bad = Name - 1", "SCN-EXPR-TYPE", "needs numbers")]
        [TestCase("@set Name = 'Ann'; Gold += Name", "SCN-EXPR-TYPE", "'Gold+=' needs a number")]
        [TestCase("@set Gold = 7 / 2.0", "SCN-VAR-TYPE", "'Gold' is Int in the blackboard preset, but '7 / 2.0' gives Float")]
        [TestCase("@set Copy = Nobody + Other", "SCN-VAR-TYPE-UNKNOWN", "only reads variables nothing sets")]
        public void Validate_ExpressionProblemsAreReportedAtTheAssignment(string source, string code, string message)
        {
            ScenarioValidationResult result = Validate(new Dictionary<string, VariableType> { ["Gold"] = VariableType.Int },
                ("A", source));

            Assert.That(result.Diagnostics.Exists(item => item.Code == code && item.Message.Contains(message)), Is.True,
                string.Join("\n", result.Diagnostics));
        }

        [Test]
        public void Validate_ExpressionsWhoseTypesNeverSettleAreErrors()
        {
            // A would be text if B were a number, and B fails if A is text: no type works for both.
            ScenarioValidationResult result = Validate(null, ("A", "@set A = B + 'x'; B = A + 1"));

            List<ScenarioDiagnostic> unknown = result.Diagnostics.FindAll(item => item.Code == "SCN-VAR-TYPE-UNKNOWN");
            Assert.That(unknown, Has.Count.EqualTo(2), string.Join("\n", result.Diagnostics));
            Assert.That(result.Inputs.InferredVariables.ContainsKey("A"), Is.False);
            Assert.That(result.Inputs.InferredVariables.ContainsKey("B"), Is.False);
        }

        [Test]
        public void Validate_ReadingAnInvalidExpressionIsReportedOnlyWhereItIsInvalid()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@set X = 'a' - 1; Y = X + 1"));

            Assert.That(result.Diagnostics.FindAll(item => item.Code == "SCN-EXPR-TYPE"), Has.Count.EqualTo(1),
                string.Join("\n", result.Diagnostics));
            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-VAR-TYPE-UNKNOWN"), Is.False);
        }

        [Test]
        public void Validate_IfConditionsMustGiveTrueOrFalse()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@set Gold = 1; Name = 'x'"),
                ("B", "@branch if:\"Gold\" true:A\n@branch if:\"Name > 1\" true:A\n@branch if:\"Gold > 0 && Planned\" true:A"));

            List<ScenarioDiagnostic> typeErrors = result.Diagnostics.FindAll(item => item.Code == "SCN-EXPR-TYPE");
            Assert.That(typeErrors.Select(item => item.Line), Is.EquivalentTo(new[] { 1, 2 }), string.Join("\n", result.Diagnostics));
            Assert.That(typeErrors[0].Message, Does.Contain("must give true or false"));
            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-VAR-UNASSIGNED" && item.Message.Contains("'Planned'")),
                Is.True, "Variables read inside if: still get the never-set warning.");
        }

        [Test]
        public void QuickCheck_MatchesFullValidationForVariables()
        {
            ScenarioValidationResult full = ScenarioProjectValidator.Validate();
            ScenarioValidationResult quickCheck = ScenarioProjectValidator.RunQuickCheck(
                new Dictionary<string, ScenarioProjectValidator.CachedScenarioCheck>());

            CollectionAssert.AreEqual(full.Inputs.InferredVariables, quickCheck.Inputs.InferredVariables);
            CollectionAssert.AreEquivalent(VariableDiagnostics(full), VariableDiagnostics(quickCheck));
        }

        [Test]
        public void Validate_TextPlaceholders_ReportWrongTypesAndVariablesThatAreNeverSet()
        {
            ScenarioValidationResult result = Validate(null,
                ("A", "@set Name='Ann'; Gold=5\nNAR: {Name - 1} has {Gold * 2} and {Missing}\n" +
                      "@choice label:\"Pay {Gold + Name}\" target:End reason:\"Needs {Name}\""));

            List<ScenarioDiagnostic> typeErrors = result.Diagnostics.FindAll(item => item.Code == "SCN-EXPR-TYPE");
            Assert.That(typeErrors.Select(item => item.Line), Is.EquivalentTo(new[] { 2, 3 }), string.Join("\n", result.Diagnostics));
            Assert.That(typeErrors.Exists(item => item.Message.StartsWith("Text placeholder '{Name - 1}'")), Is.True);
            Assert.That(typeErrors.Exists(item => item.Message.StartsWith("Text placeholder '{Gold + Name}'")), Is.True);
            List<ScenarioDiagnostic> neverSet = result.Diagnostics.FindAll(item => item.Code == "SCN-VAR-UNASSIGNED");
            Assert.That(neverSet, Has.Count.EqualTo(1));
            Assert.That(neverSet[0].Severity, Is.EqualTo(ScenarioDiagnosticSeverity.Warning));
            Assert.That(neverSet[0].Message, Does.Contain("'Missing'"));
        }

        [Test]
        public void Validate_TextInput_ConflictsWithANumberWrittenToTheSameVariable()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@input MCName default:\"Alex\""), ("B", "@set MCName=3"));

            Assert.That(result.Inputs.InferredVariables.ContainsKey("MCName"), Is.False, "A conflicting key is left out.");
            Assert.That(result.Diagnostics.FindAll(item => item.Code == "SCN-VAR-TYPE-CONFLICT"), Has.Count.EqualTo(2),
                string.Join("\n", result.Diagnostics));
        }

        [Test]
        public void Validate_TextInput_InfersAStringVariable()
        {
            ScenarioValidationResult result = Validate(null, ("A", "@input MCName default:\"Alex\"\nNAR: Hi {MCName}, {MCName / 2}."));

            Assert.That(result.Inputs.InferredVariables["MCName"], Is.EqualTo(VariableType.String));
            List<ScenarioDiagnostic> typeErrors = result.Diagnostics.FindAll(item => item.Code == "SCN-EXPR-TYPE");
            Assert.That(typeErrors, Has.Count.EqualTo(1), string.Join("\n", result.Diagnostics));
            Assert.That(typeErrors[0].Message, Does.StartWith("Text placeholder '{MCName / 2}'"));
        }

        [Test]
        public void Validate_DisplayNamePlaceholders_ReportWrongTypesAndVariablesThatAreNeverSetAtTheCharactersAsset()
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            TextAsset asset = new TextAsset("@input MCName default:\"Alex\"");
            _created.Add(asset);
            result.TextScenarios.Add("A", asset);
            result.TextAnalyses.Add("A", ScenarioTextParser.Analyze(asset.text, "A", asset));
            List<ScenarioTextPlaceholderUsage> displayNamePlaceholders = new List<ScenarioTextPlaceholderUsage>
            {
                new ScenarioTextPlaceholderUsage { Expression = "MCName", Range = new ScenarioSourceRange { CommandIndex = 0 } },
                new ScenarioTextPlaceholderUsage { Expression = "MCName - 1", Range = new ScenarioSourceRange { CommandIndex = 1 } },
                new ScenarioTextPlaceholderUsage { Expression = "Nickname", Range = new ScenarioSourceRange { CommandIndex = 2 } },
            };

            ScenarioVariableCatalog.Validate(result, new Dictionary<string, VariableType>(), "Characters.asset", displayNamePlaceholders);

            Assert.That(result.Diagnostics.Select(item => item.Code + "|" + item.AssetPath + "|" + item.CommandIndex),
                Is.EquivalentTo(new[] { "SCN-EXPR-TYPE|Characters.asset|1", "SCN-VAR-UNASSIGNED|Characters.asset|2" }),
                string.Join("\n", result.Diagnostics));
        }

        private static List<string> VariableDiagnostics(ScenarioValidationResult result)
        {
            return result.Diagnostics.Where(item => item.Code.StartsWith("SCN-VAR-") || item.Code == "SCN-CONDITION-TYPE")
                .Select(item => item.Code + "|" + item.AssetPath + "|" + item.Line + "|" + item.Message).ToList();
        }

        private ScenarioValidationResult Validate(Dictionary<string, VariableType> preset,
            params (string Id, string Source)[] scenarios)
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            foreach ((string id, string source) in scenarios)
            {
                TextAsset asset = new TextAsset(source);
                _created.Add(asset);
                asset.name = id;
                result.TextScenarios.Add(id, asset);
                result.TextAnalyses.Add(id, ScenarioTextParser.Analyze(source, id, asset));
            }

            ScenarioVariableCatalog.Validate(result, preset ?? new Dictionary<string, VariableType>());
            return result;
        }
    }
}