using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;
using UnityEngine.TestTools;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioRunnerTests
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
        public async Task OnScenarioRunEnd_NestedScenarioCompletes_FiresAfterOuterScenarioCommands()
        {
            ScenarioRunner runner = NewRunner();
            List<string> executionOrder = new List<string>();
            InlineScenario nestedScenario = new InlineScenario("Nested", new CallbackCommand(() => executionOrder.Add("nested")));
            InlineScenario outerScenario = new InlineScenario("Outer",
                new CallbackCommand((scenarioRunner, ct) => scenarioRunner.ExecuteNestedScenarioAsync(nestedScenario, ct)),
                new CallbackCommand(() => executionOrder.Add("outer")));
            runner.OnScenarioRunEnd += () => executionOrder.Add("run-end");

            await runner.PlayScenarioAsync(outerScenario);

            Assert.That(executionOrder, Is.EqualTo(new[] { "nested", "outer", "run-end" }));
        }

        [Test]
        public async Task PlayScenarioAsync_NestedCycle_StopsAndReportsFailure()
        {
            ScenarioRunner runner = NewRunner();
            InlineScenario scenario = null;
            scenario = new InlineScenario("Cycle",
                new CallbackCommand((scenarioRunner, ct) => scenarioRunner.ExecuteNestedScenarioAsync(scenario, ct)));

            LogAssert.Expect(LogType.Error, new Regex("Nested scenario cycle detected"));
            await runner.PlayScenarioAsync(scenario);

            Assert.That(runner.LastFailure, Is.Not.Null);
            Assert.That(runner.LastFailure.ExecutionMode, Is.EqualTo("nested"));
        }

        [Test]
        public async Task PlayScenarioAsync_CommandThrows_StopsAndReportsContextualFailure()
        {
            ScenarioRunner runner = NewRunner();
            InlineScenario scenario = new InlineScenario("Failure",
                new CallbackCommand((_, _) => throw new InvalidOperationException("boom")));

            LogAssert.Expect(LogType.Error, new Regex("Unhandled normal exception: boom"));
            await runner.PlayScenarioAsync(scenario);

            Assert.That(runner.LastFailure, Is.Not.Null);
            Assert.That(runner.LastFailure.ScenarioId, Is.EqualTo("Failure"));
            Assert.That(runner.LastFailure.CommandIndex, Is.EqualTo(0));
            Assert.That(runner.LastFailure.Exception, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public async Task StopScenarioAsync_CancelledCommand_InvokesCancellationCleanup()
        {
            ScenarioRunner runner = NewRunner();
            bool cancelled = false;
            InlineScenario scenario = new InlineScenario("Cancellation",
                new CallbackCommand(async (_, ct) => await UniTask.Delay(TimeSpan.FromSeconds(30), cancellationToken: ct),
                    () =>
                    {
                        cancelled = true;
                        return UniTask.CompletedTask;
                    }));

            UniTask<ScenarioRunResult> run = runner.PlayScenarioAsync(scenario);
            await UniTask.Yield();
            await runner.StopScenarioAsync();
            await run;

            Assert.That(cancelled, Is.True);
        }

        [Test]
        public async Task RestoreState_DialogueBoundary_RedisplaysLineThenUsesNormalExecution()
        {
            List<bool> restoringModes = new List<bool>();
            ScenarioRunner runner = NewRunner();
            InitRunnerWithCharacter(runner, "Speaker");
            ScenarioDatabase database = NewDatabaseFor(runner);
            SoScenario scenario = NewScenarioInDatabase(database, "DialogueResume",
                new CommandTextDialogue { SpeakerId = "Speaker", DialogueLine = "Line" },
                new CallbackCommand((scenarioRunner, _) =>
                {
                    restoringModes.Add(scenarioRunner.IsRestoring);
                    return UniTask.CompletedTask;
                }));
            TaskCompletionSource<bool> dialogueStarted = new TaskCompletionSource<bool>();
            TaskCompletionSource<bool> advanceFirstLine = new TaskCompletionSource<bool>();
            int dialogueCalls = 0;
            runner.OnDialogueRequested = async (_, _, _, _) =>
            {
                dialogueCalls++;
                if (dialogueCalls == 1)
                {
                    dialogueStarted.TrySetResult(true);
                    await advanceFirstLine.Task;
                }
            };

            UniTask<ScenarioRunResult> firstRun = runner.PlayScenarioAsync(scenario);
            await dialogueStarted.Task;
            ScenarioStateCaptureResult capture = await runner.CaptureStateAsync();
            advanceFirstLine.TrySetResult(true);
            await firstRun;

            ScenarioRunResult restored = await runner.RestoreStateAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(dialogueCalls, Is.EqualTo(2));
            Assert.That(restoringModes, Is.EqualTo(new[] { false, false }));
        }

        [Test]
        public async Task RestoreState_CommittedChoice_FollowsRecordedTargetWithoutShowingChoiceAgain()
        {
            int targetExecutions = 0;
            ScenarioRunner runner = NewRunner();
            ScenarioDatabase database = NewDatabaseFor(runner);
            SoScenario root = NewScenarioInDatabase(database, "ChoiceRoot", new CommandChoice
            {
                Choices = new List<ChoiceEntry>
                {
                    new ChoiceEntry
                    {
                        ChoiceId = "Go",
                        Label = "Go",
                        TargetType = ScenarioTargetType.SoScenario,
                        SoScenarioId = "ChoiceTarget",
                    },
                },
            });
            NewScenarioInDatabase(database, "ChoiceTarget", new CallbackCommand(() => targetExecutions++));
            int choiceRequestCount = 0;
            runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequestCount++;
                return UniTask.FromResult(0);
            };
            ScenarioStateCaptureResult capture = null;
            runner.OnDecisionRecorded += _ => capture = runner.CaptureStateAsync().GetAwaiter().GetResult();

            ScenarioRunResult firstRun = await runner.PlayScenarioAsync(root);
            ScenarioRunResult restored = await runner.RestoreStateAsync(capture?.State);

            Assert.That(firstRun.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Assert.That(capture.State.CommandPhase, Is.EqualTo(ScenarioCommandPhase.Completed));
            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(choiceRequestCount, Is.EqualTo(1));
            Assert.That(targetExecutions, Is.EqualTo(2));
        }

        [Test]
        public async Task RestoreState_ReplaysEarlierSiblingAndMatchesRepeatedNestedInvocation()
        {
            int childTailExecutions = 0;
            ScenarioRunner runner = NewRunner();
            InitRunnerWithCharacter(runner, "Speaker");
            ScenarioDatabase database = NewDatabaseFor(runner);
            SoScenario root = NewScenarioInDatabase(database, "NestedRoot",
                new CommandNestScenario { TargetScenarioId = "EarlierSibling" },
                new CommandNestScenario { TargetScenarioId = "RepeatedChild" },
                new CommandNestScenario { TargetScenarioId = "RepeatedChild" });
            NewScenarioInDatabase(database, "EarlierSibling", new CallbackCommand(() => { }));
            NewScenarioInDatabase(database, "RepeatedChild",
                new CommandTextDialogue { SpeakerId = "Speaker", DialogueLine = "Line" },
                new CallbackCommand(() => childTailExecutions++, ScenarioRestorePolicy.ReplayState));
            TaskCompletionSource<bool> targetDialogueStarted = new TaskCompletionSource<bool>();
            TaskCompletionSource<bool> advanceTargetDialogue = new TaskCompletionSource<bool>();
            int dialogueCalls = 0;
            runner.OnDialogueRequested = async (_, _, _, _) =>
            {
                dialogueCalls++;
                if (dialogueCalls == 2)
                {
                    targetDialogueStarted.TrySetResult(true);
                    await advanceTargetDialogue.Task;
                }
            };

            UniTask<ScenarioRunResult> firstRun = runner.PlayScenarioAsync(root);
            await targetDialogueStarted.Task;
            ScenarioStateCaptureResult capture = await runner.CaptureStateAsync();
            advanceTargetDialogue.TrySetResult(true);
            await firstRun;

            ScenarioRunResult restored = await runner.RestoreStateAsync(capture.State);

            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Assert.That(capture.State.CallStack, Has.Count.EqualTo(2));
            Assert.That(capture.State.CallStack[1].ScenarioId, Is.EqualTo("RepeatedChild"));
            Assert.That(capture.State.CallStack[1].InvocationOrdinal, Is.EqualTo(1));
            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(dialogueCalls, Is.EqualTo(3));
            Assert.That(childTailExecutions, Is.EqualTo(4));
        }

        [Test]
        public async Task PlayScenarioAsync_ReplacementReturnsEachCallersOwnResult()
        {
            ScenarioRunner runner = NewRunner();
            List<string> eventOrder = new List<string>();
            InlineScenario slowScenario = new InlineScenario("Slow",
                new CallbackCommand(async (_, ct) => await UniTask.Delay(TimeSpan.FromSeconds(30), cancellationToken: ct)));
            InlineScenario replacementScenario = new InlineScenario("Replacement",
                new CallbackCommand(() => eventOrder.Add("replacement-command")));
            runner.OnScenarioRunEnd += () => eventOrder.Add("run-end");

            UniTask<ScenarioRunResult> active = runner.PlayScenarioAsync(slowScenario);
            await UniTask.Yield();
            UniTask<ScenarioRunResult> replacement = runner.PlayScenarioAsync(replacementScenario);

            ScenarioRunResult replacedResult = await active;
            ScenarioRunResult completedResult = await replacement;

            Assert.That(replacedResult.Status, Is.EqualTo(ScenarioRunStatus.Replaced));
            Assert.That(replacedResult.RootScenarioId, Is.EqualTo("Slow"));
            Assert.That(completedResult.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(completedResult.RootScenarioId, Is.EqualTo("Replacement"));
            Assert.That(completedResult.RunId, Is.Not.EqualTo(replacedResult.RunId));
            Assert.That(eventOrder, Is.EqualTo(new[] { "run-end", "replacement-command", "run-end" }));
        }

        [Test]
        public async Task PlayScenarioAsync_CommandHasError_ReturnsFailedResult()
        {
            ScenarioRunner runner = NewRunner();
            CallbackCommand command = null;
            command = new CallbackCommand(() =>
            {
                command.HasError = true;
                command.ErrorMessage = "Command reported a failure.";
            });
            InlineScenario scenario = new InlineScenario("CommandFailure", command);
            LogAssert.Expect(LogType.Error, new Regex("Command reported a failure"));

            ScenarioRunResult result = await runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(result.CommandIndex, Is.EqualTo(0));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ActiveUiFailure_StopsWithoutThrowingOrRecordingAChoice(bool choice)
        {
            ScenarioRunner runner = NewRunner();
            if (!choice)
            {
                InitRunnerWithCharacter(runner, "NAR");
            }

            bool followingCommandExecuted = false;
            runner.OnDialogueRequested = (_, _, _, _) =>
            {
                Assert.That(runner.FailCurrentCommand("Dialogue UI could not be shown."), Is.True);
                return UniTask.CompletedTask;
            };
            runner.OnChoiceRequested = (_, _) =>
            {
                Assert.That(runner.FailCurrentCommand("Dialogue UI could not be shown."), Is.True);
                return UniTask.FromResult(-1);
            };
            CommandBase command = choice
                ? new CommandChoice { Choices = new List<ChoiceEntry> { new ChoiceEntry { ChoiceId = "leave", Label = "Leave", TargetType = ScenarioTargetType.TextScenario, TextScenarioId = "End" } } }
                : new CommandTextDialogue { StableLineId = "greeting", SpeakerId = "NAR", DialogueLine = "Hello" };
            InlineScenario scenario = new InlineScenario("UiFailure", command,
                new CallbackCommand(() => followingCommandExecuted = true));
            LogAssert.Expect(LogType.Error, new Regex("Dialogue UI could not be shown"));

            ScenarioRunResult result = await runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(runner.LastFailure.Exception, Is.Null);
            Assert.That(runner.DecisionHistory, Is.Empty);
            Assert.That(followingCommandExecuted, Is.False);
            Assert.That(runner.FailCurrentCommand("No active command"), Is.False);
        }

        [Test]
        public async Task PlayScenarioAsync_InvalidNestedTextScenario_ReportsFailureAndStopsFollowingCommands()
        {
            ScenarioRunner runner = NewRunner();
            ScenarioDatabase database = NewDatabaseFor(runner);
            NewTextScenarioInDatabase(database, "Invalid", "@delay time:1 typo:2");
            bool followingCommandExecuted = false;
            InlineScenario scenario = new InlineScenario("Outer",
                new CommandNestTextScenario { TargetTextScenarioId = "Invalid" },
                new CallbackCommand(() => followingCommandExecuted = true));

            LogAssert.Expect(LogType.Error,
                "[ScenarioParser] Line 1: @delay: unknown named argument 'typo'.");
            LogAssert.Expect(LogType.Error,
                "[ScenarioDatabase] Text scenario 'Invalid' contains parse errors and cannot be loaded.");
            LogAssert.Expect(LogType.Error, new Regex("Text scenario 'Invalid' contains parse errors"));
            await runner.PlayScenarioAsync(scenario);

            Assert.That(followingCommandExecuted, Is.False);
            Assert.That(runner.LastFailure, Is.Not.Null);
            Assert.That(runner.LastFailure.ScenarioId, Is.EqualTo("Outer"));
            Assert.That(runner.LastFailure.CommandIndex, Is.EqualTo(0));
            Assert.That(runner.LastFailure.Message, Does.Contain("parse errors"));
        }

        [TestCase("asset", false)]
        [TestCase("text", false)]
        [TestCase("direct", false)]
        [TestCase("asset", true)]
        [TestCase("text", true)]
        [TestCase("direct", true)]
        public async Task NestedChoiceFailure_StopsEveryCallerAndAllowsAnotherRun(string childKind, bool fastForward)
        {
            const string childSource = "@choice id:blocked label:Leave target:End condition:Allowed:IsTrue";
            ScenarioRunner runner = NewRunner();
            ScenarioDatabase database = NewDatabaseFor(runner);
            TextAsset source = NewTextScenarioInDatabase(database, "Child", childSource);
            NewScenarioInDatabase(database, "End");
            SoScenario child = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(child);
            child.ScenarioId = "Child";
            child.Commands = new List<CommandBase>(ScenarioTextParser.ParseDocument(childSource, "Child").Commands);
            // The asset copy of the child is listed under another key than its own id.
            database.SoScenarios.Add("ChildAsset", child);
            CommandBase nest;
            if (childKind == "asset")
            {
                nest = new CommandNestScenario { TargetScenarioId = "ChildAsset" };
            }
            else if (childKind == "text")
            {
                nest = new CommandNestTextScenario { TargetTextScenarioId = "Child" };
            }
            else
            {
                nest = new CommandPlayTextScenario { ScenarioAsset = source };
            }

            int laterEffects = 0;
            CallbackCommand probe = new CallbackCommand(() => laterEffects++);
            InlineScenario middle = new InlineScenario("Middle", nest, probe);
            InlineScenario root = new InlineScenario("Root",
                new CallbackCommand((activeRunner, ct) =>
                {
                    activeRunner.Blackboard.SetBool("Allowed", false);
                    if (fastForward)
                    {
                        activeRunner.TriggerFastForward();
                    }

                    return activeRunner.ExecuteNestedScenarioAsync(middle, ct);
                }), probe);
            int failures = 0;
            int completions = 0;
            runner.OnExecutionFailed += _ => failures++;
            runner.OnRunCompleted += _ => completions++;
            LogAssert.Expect(LogType.Error, new Regex("all visible choices are disabled"));
            LogAssert.Expect(LogType.Error, new Regex("all visible choices are disabled"));

            ScenarioRunResult result = await runner.PlayScenarioAsync(root);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(result.LastScenarioId, Is.EqualTo("Child"));
            Assert.That(result.CommandIndex, Is.Zero);
            Assert.That(result.ExecutionMode, Is.EqualTo(fastForward ? "fast-forward" : "normal"));
            Assert.That(laterEffects, Is.Zero);
            Assert.That(failures, Is.EqualTo(1));
            Assert.That(completions, Is.EqualTo(1));
            Assert.That((await runner.PlayScenarioAsync(new InlineScenario("Next", probe))).Status,
                Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(laterEffects, Is.EqualTo(1));
        }

        [Test]
        public async Task Restore_NestedReplayFailureStopsBeforeTheSavedDialogue()
        {
            CallbackCommand failingReplay = null;
            failingReplay = new CallbackCommand((activeRunner, _) =>
            {
                if (activeRunner.IsRestoring)
                {
                    failingReplay.HasError = true;
                    failingReplay.ErrorMessage = "Nested replay resource failed.";
                }

                return UniTask.CompletedTask;
            }, restorePolicy: ScenarioRestorePolicy.ReplayState);
            ScenarioRunner runner = NewRunner();
            InitRunnerWithCharacter(runner, "NAR");
            ScenarioDatabase database = NewDatabaseFor(runner);
            SoScenario root = NewScenarioInDatabase(database, "Root",
                new CommandNestScenario { TargetScenarioId = "Child" },
                new CommandTextDialogue { StableLineId = "checkpoint", SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            NewScenarioInDatabase(database, "Child", failingReplay);
            TaskCompletionSource<bool> advance = new TaskCompletionSource<bool>();
            int dialogueCalls = 0;
            runner.OnDialogueRequested = async (_, _, _, _) =>
            {
                dialogueCalls++;
                await advance.Task;
            };
            UniTask<ScenarioRunResult> firstRun = runner.PlayScenarioAsync(root);
            ScenarioStateCaptureResult capture = await runner.CaptureStateAsync();
            advance.SetResult(true);
            Assert.That((await firstRun).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            LogAssert.Expect(LogType.Error, new Regex("Nested replay resource failed"));

            ScenarioRunResult result = await runner.RestoreStateAsync(capture.State);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(result.LastScenarioId, Is.EqualTo("Child"));
            Assert.That(result.ExecutionMode, Is.EqualTo("restore"));
            Assert.That(dialogueCalls, Is.EqualTo(1), "The failed replay must never reach the saved dialogue.");
        }

        [Test]
        public async Task DirectTextAsset_ExecutesInlineDialogueAndChoiceIds()
        {
            ScenarioRunner runner = NewRunner();
            InitRunnerWithCharacter(runner, "NAR");
            ScenarioDatabase database = NewDatabaseFor(runner);
            TextAsset source = NewTextScenarioInDatabase(database, "Start",
                "@dialogue id:greeting speaker:NAR text:Hello\n@choice id:leave label:Leave target:End");
            NewTextScenarioInDatabase(database, "End", "");
            string spoken = null;
            string selected = null;
            runner.OnDialogueRequested = (_, _, text, _) =>
            {
                spoken = text;
                return UniTask.CompletedTask;
            };
            runner.OnChoiceRequested = (choices, _) =>
            {
                selected = choices[0].ChoiceId;
                return UniTask.FromResult(0);
            };

            await runner.PlayScenarioAsync(new InlineScenario("Outer", new CommandPlayTextScenario { ScenarioAsset = source }));

            Assert.That(runner.LastFailure, Is.Null);
            Assert.That(spoken, Is.EqualTo("Hello"));
            Assert.That(selected, Is.EqualTo("leave"));
            Assert.That(((CommandTextDialogue)database.GetTextScenario(source).Commands[0]).LineId, Is.EqualTo("greeting"));
        }

        private ScenarioRunner NewRunner()
        {
            GameObject runnerObject = new GameObject("Scenario Runner");
            _created.Add(runnerObject);
            return runnerObject.AddComponent<ScenarioRunner>();
        }

        private ScenarioDatabase NewDatabaseFor(ScenarioRunner runner)
        {
            if (runner.Database != null) return runner.Database;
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

        private TextAsset NewTextScenarioInDatabase(ScenarioDatabase database, string id, string text)
        {
            TextAsset source = new TextAsset(text);
            _created.Add(source);
            database.TextScenarios.Add(id, source);
            return source;
        }

        private void InitRunnerWithCharacter(ScenarioRunner runner, string id)
        {
            ScenarioDatabase database = NewDatabaseFor(runner);
            database.Characters = TestCharacterCasts.With(new CharacterRecord(id.ToUpperInvariant(), id));
            _created.Add(database.Characters);
            runner.SetCommandPreparer(new EmptyCommandPreparer());
        }
    }
}