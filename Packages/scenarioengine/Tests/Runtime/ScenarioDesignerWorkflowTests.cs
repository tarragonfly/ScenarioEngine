using System.Collections.Generic;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEngine;
using UnityEngine.TestTools;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioDesignerWorkflowTests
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
        public void EvaluateDetailed_InvalidNumericComparison_ReportsInvalidComparison()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetInt("Gold", 20);
            ScenarioCondition condition = new ScenarioCondition
            {
                VariableKey = "Gold",
                Operator = ConditionOperator.GreaterThan,
                CompareValue = "not-a-number",
            };

            ScenarioConditionEvaluation evaluation = condition.EvaluateDetailed(blackboard);

            Assert.That(evaluation.Result, Is.False);
            Assert.That(evaluation.HasInvalidComparisonValue, Is.True);
            Assert.That(evaluation.ActualValue, Is.EqualTo("20"));
        }

        [TestCase(ConditionOperator.Equals, false)]
        [TestCase(ConditionOperator.NotEquals, true)]
        public void EvaluateDetailed_MissingValueComparedToEmpty_PreservesMissingSemantics(
            ConditionOperator conditionOperator, bool expected)
        {
            ScenarioCondition condition = new ScenarioCondition
            {
                VariableKey = "Missing",
                Operator = conditionOperator,
                CompareValue = string.Empty,
            };

            ScenarioConditionEvaluation evaluation = condition.EvaluateDetailed(new ScenarioBlackboard());

            Assert.That(evaluation.IsMissing, Is.True);
            Assert.That(evaluation.Result, Is.EqualTo(expected));
        }

        [Test]
        public void EvaluateDetailed_StoredEmptyValueEqualsEmpty_ReturnsTrue()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetString("Present", string.Empty);
            ScenarioCondition condition = new ScenarioCondition
            {
                VariableKey = "Present",
                Operator = ConditionOperator.Equals,
                CompareValue = string.Empty,
            };

            ScenarioConditionEvaluation evaluation = condition.EvaluateDetailed(blackboard);

            Assert.That(evaluation.IsMissing, Is.False);
            Assert.That(evaluation.Result, Is.True);
        }

        [Test]
        public async Task PlayScenarioFromCommandAsync_StartsAtRequestedCommand()
        {
            ScenarioRunner runner = NewRunner();
            List<int> execution = new List<int>();
            InlineScenario scenario = new InlineScenario("Preview",
                new CallbackCommand(() => execution.Add(0)),
                new CallbackCommand(() => execution.Add(1)));

            await runner.PlayScenarioFromCommandAsync(scenario, 1, ScenarioRunOptions.CreatePreview(1));

            Assert.That(execution, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public async Task CommandChoice_ConditionalAvailability_PresentsDisabledAndRecordsDecision()
        {
            ConditionGroup unavailable = new ConditionGroup
            {
                Conditions = new List<ScenarioCondition>
                {
                    new ScenarioCondition {VariableKey = "CanContinue", Operator = ConditionOperator.IsTrue},
                },
            };
            ScenarioRunner runner = NewRunner();
            ScenarioDatabase database = NewDatabaseFor(runner);
            SoScenario source = NewScenarioInDatabase(database, "Source", new CommandChoice
            {
                Choices = new List<ChoiceEntry>
                {
                    new ChoiceEntry
                    {
                        ChoiceId = "Hidden",
                        Label = "Hidden",
                        TargetType = ScenarioTargetType.SoScenario,
                        SoScenarioId = "Target",
                        AvailabilityCondition = unavailable,
                        UnavailableBehavior = UnavailableChoiceBehavior.Hidden,
                    },
                    new ChoiceEntry
                    {
                        ChoiceId = "Disabled",
                        Label = "Disabled",
                        TargetType = ScenarioTargetType.SoScenario,
                        SoScenarioId = "Target",
                        AvailabilityCondition = unavailable,
                        UnavailableBehavior = UnavailableChoiceBehavior.Disabled,
                        UnavailableReason = "Requires CanContinue.",
                    },
                    new ChoiceEntry
                    {
                        ChoiceId = "Enabled",
                        Label = "Enabled",
                        TargetType = ScenarioTargetType.SoScenario,
                        SoScenarioId = "Target",
                    },
                },
            });
            NewScenarioInDatabase(database, "Target");
            List<ResolvedChoice> received = null;
            runner.OnChoiceRequested = (choices, _) =>
            {
                received = choices;
                return UniTask.FromResult(1);
            };

            await runner.PlayScenarioAsync(source);

            Assert.That(received, Has.Count.EqualTo(2));
            Assert.That(received[0].ChoiceId, Is.EqualTo("Disabled"));
            Assert.That(received[0].IsEnabled, Is.False);
            Assert.That(received[0].UnavailableReason, Is.EqualTo("Requires CanContinue."));
            Assert.That(received[1].ChoiceId, Is.EqualTo("Enabled"));
            Assert.That(received[1].IsEnabled, Is.True);
            Assert.That(runner.DecisionHistory, Has.Count.EqualTo(1));
            Assert.That(runner.DecisionHistory[0].ChoiceId, Is.EqualTo("Enabled"));
            Assert.That(runner.DecisionHistory[0].TargetScenarioId, Is.EqualTo("Target"));
            Assert.That(runner.DecisionHistory, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task CommandChoice_AllVisibleChoicesDisabled_CompletesWithCommandError()
        {
            ScenarioRunner runner = NewRunner();
            ScenarioDatabase database = NewDatabaseFor(runner);
            SoScenario source = NewScenarioInDatabase(database, "DisabledSource", new CommandChoice
            {
                Choices = new List<ChoiceEntry>
                {
                    new ChoiceEntry
                    {
                        ChoiceId = "Disabled",
                        Label = "Disabled",
                        TargetType = ScenarioTargetType.SoScenario,
                        SoScenarioId = "DisabledTarget",
                        AvailabilityCondition = new ConditionGroup
                        {
                            Conditions = new List<ScenarioCondition>
                            {
                                new ScenarioCondition {VariableKey = "Unavailable", Operator = ConditionOperator.IsTrue},
                            },
                        },
                        UnavailableBehavior = UnavailableChoiceBehavior.Disabled,
                    },
                },
            });
            NewScenarioInDatabase(database, "DisabledTarget");
            bool choiceUiRequested = false;
            runner.OnChoiceRequested = (_, _) =>
            {
                choiceUiRequested = true;
                return UniTask.FromResult(0);
            };

            LogAssert.Expect(LogType.Error, "[CommandChoice] CommandChoice: all visible choices are disabled.");
            LogAssert.Expect(LogType.Error,
                "[ScenarioRunner] Scenario 'DisabledSource', command [0] CommandChoice, normal: CommandChoice: all visible choices are disabled.");
            await runner.PlayScenarioAsync(source);

            CommandChoice command = source.Commands[0] as CommandChoice;
            Assert.That(choiceUiRequested, Is.False);
            Assert.That(command.HasError, Is.True);
            Assert.That(command.ErrorMessage, Does.Contain("all visible choices are disabled"));
        }

        [Test]
        public void PreviewValidator_UndeclaredOverride_RejectsPreview()
        {
            ScenarioDatabase database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(database);
            NewScenarioInDatabase(database, "Preview", new CommandDelay());
            ScenarioBlackboardPreset preset = ScriptableObject.CreateInstance<ScenarioBlackboardPreset>();
            _created.Add(preset);
            preset.Entries.Add(new BlackboardPresetEntry { Key = "Declared", Type = VariableType.Bool });
            List<ScenarioVariableOverride> overrides = new List<ScenarioVariableOverride>
            {
                new ScenarioVariableOverride {Key = "Undeclared", Type = VariableType.Bool, Value = "true"},
            };

            bool valid = ScenarioPreviewValidator.TryValidate(database, preset, "Preview", 0, overrides,
                out string error);

            Assert.That(valid, Is.False);
            Assert.That(error, Does.Contain("no scenario sets it"));
        }

        // Edit Mode runs no Awake, so the runner has no character registry or command preparer. These tests
        // don't need either.
        private ScenarioRunner NewRunner()
        {
            GameObject runnerObject = new GameObject("Scenario Runner");
            _created.Add(runnerObject);
            return runnerObject.AddComponent<ScenarioRunner>();
        }

        private ScenarioDatabase NewDatabaseFor(ScenarioRunner runner)
        {
            ScenarioDatabase database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(database);
            runner.Database = database;
            return database;
        }

        private SoScenario NewScenarioInDatabase(ScenarioDatabase database, string id, params CommandBase[] commands)
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            database.SoScenarios.Add(id, scenario);
            return scenario;
        }
    }
}