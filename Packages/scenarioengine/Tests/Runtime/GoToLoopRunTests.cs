using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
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
    public sealed class GoToLoopRunTests
    {
        private const string LimitError = "go-tos without waiting for the player";

        private readonly List<Object> _created = new List<Object>();
        private readonly List<string> _started = new List<string>();
        private ScenarioRunner _runner;
        private ScenarioDatabase _database;
        private UniTaskCompletionSource _openLine;
        private UniTaskCompletionSource<int> _openChoice;
        private UniTaskCompletionSource<string> _openInput;
        private UniTaskCompletionSource _openShopScreen;
        private string[] _shownOptions;
        private string _shownLine;

        [SetUp]
        public void SetUp()
        {
            GameObject runnerObject = new GameObject("Scenario Runner");
            _created.Add(runnerObject);
            _runner = runnerObject.AddComponent<ScenarioRunner>();
            _database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(_database);
            _database.Characters = TestCharacterCasts.With(new CharacterRecord("NAR", "NAR"));
            _created.Add(_database.Characters);
            _runner.Database = _database;
            _runner.SetCommandPreparer(new EmptyCommandPreparer());
            _runner.OnScenarioStart += _started.Add;
            _runner.OnDialogueRequested = (_, _, line, ct) =>
            {
                _shownLine = line;
                _openLine = new UniTaskCompletionSource();
                return _openLine.Task.AttachExternalCancellation(ct);
            };
            _runner.OnChoiceRequested = (choices, ct) =>
            {
                _shownOptions = choices.Select(choice => choice.Label).ToArray();
                _openChoice = new UniTaskCompletionSource<int>();
                return _openChoice.Task.AttachExternalCancellation(ct);
            };
            _runner.OnTextInputRequested = (_, ct) =>
            {
                _openInput = new UniTaskCompletionSource<string>();
                return _openInput.Task.AttachExternalCancellation(ct);
            };
        }

        [TearDown]
        public void TearDown()
        {
            for (int index = _created.Count - 1; index >= 0; index--)
            {
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            }

            _created.Clear();
            _started.Clear();
            _openLine = null;
            _openChoice = null;
            _openInput = null;
            _openShopScreen = null;
        }

        [Test]
        public async Task HubMenu_ReturnsAfterEachTopicInOneRunUntilThePlayerPicksTheExit()
        {
            TextScenario hub = AddHubAndTopic();
            List<string> madeChoices = new List<string>();
            List<int> visitOrdinals = new List<int>();
            _runner.OnChoiceMade += (choiceId, index) => madeChoices.Add(choiceId + index);
            _runner.OnDecisionRecorded += decision => visitOrdinals.Add(decision.VisitOrdinal);

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(hub).AsTask();
            for (int pass = 0; pass < 4; pass++)
            {
                PickOption("Ask");
                ReadLine();
            }
            PickOption("Leave");
            ScenarioRunResult result = await run;

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_started, Is.EqualTo(new[] { "Hub", "Topic", "Hub", "Topic", "Hub", "Topic", "Hub", "Topic", "Hub", "Exit" }));
            Assert.That(_runner.Blackboard.GetInt("Asked"), Is.EqualTo(4));
            Assert.That(madeChoices, Is.EqualTo(new[] { "Ask0", "Ask0", "Ask0", "Ask0", "Leave1" }));
            Assert.That(visitOrdinals, Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
        }

        [Test]
        public async Task BranchLoopOfThreeScenarios_RepeatsUntilItsConditionEnds()
        {
            TextScenario morning = AddText("Morning", "@set Day+=1\nNAR: Morning\n@goto Noon");
            AddText("Noon", "@goto Evening");
            AddText("Evening", "@branch if:\"Day < 3\" true:Morning false:Ending");
            AddText("Ending", "@log msg:Done");

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(morning).AsTask();
            for (int day = 0; day < 3; day++) ReadLine();
            ScenarioRunResult result = await run;

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_started.Count(id => id == "Morning"), Is.EqualTo(3));
            Assert.That(_started.Last(), Is.EqualTo("Ending"));
        }

        [TestCase("NAR: Wait")]
        [TestCase("@choice label:Again target:First")]
        [TestCase("@input Answer default:Alex")]
        public async Task ThreeGoTosBetweenPlayerWaits_RepeatAHundredTimesWithALimitOfFive(string wait)
        {
            SetGoToLimit(5);
            bool choiceJumps = wait.StartsWith("@choice", StringComparison.Ordinal);
            TextScenario start = AddText("Start", choiceJumps ? wait : wait + "\n@goto First");
            AddText("First", "@goto Second");
            AddText("Second", "@goto Start");

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(start).AsTask();
            for (int pass = 0; pass < 100; pass++) AnswerOpenRequest();

            Assert.That(_runner.LastFailure, Is.Null);
            Assert.That(run.IsCompleted, Is.False);
            Assert.That(_started.Count(id => id == "Start"), Is.EqualTo(101));
            Assert.That((await _runner.StopScenarioAsync()).Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
        }

        [TestCase("normal")]
        [TestCase("fast-forward")]
        public async Task LoopThatNeverWaits_FailsOnceTheLimitIsPassed(string mode)
        {
            SetGoToLimit(5);
            TextScenario ping = AddText("Ping", "@goto Pong\nNAR: Selected");
            AddText("Pong", "@goto Ping");
            ScenarioRunOptions options = new ScenarioRunOptions();
            _runner.OnBeforeCommandExecute += (_, _, _) =>
            {
                if (mode == "fast-forward") _runner.TriggerFastForward();
            };
            int failures = 0;
            _runner.OnExecutionFailed += _ => failures++;
            LogAssert.Expect(LogType.Error, new Regex(LimitError));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(ping, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(result.ExecutionMode, Is.EqualTo(mode));
            Assert.That(result.Message, Does.StartWith("Scenario 'Pong' goes to 'Ping' after 5 " + LimitError));
            Assert.That(_started, Has.Count.EqualTo(6));
            Assert.That(failures, Is.EqualTo(1));
        }

        [Test]
        public async Task LoopThatNeverWaits_FailsAtTheDefaultLimit()
        {
            TextScenario self = AddText("Self", "@set Passes+=1\n@goto Self");
            LogAssert.Expect(LogType.Error, new Regex(LimitError));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(self);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(_runner.Blackboard.GetInt("Passes"), Is.EqualTo(ScenarioRunner.DefaultMaxGoTosBetweenPlayerWaits + 1));
        }

        [Test]
        public async Task LoopThatNeverWaits_GivesTheGameFramesToStopIt()
        {
            TextScenario self = AddText("Self", "@goto Self");

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(self).AsTask();

            Assert.That(run.IsCompleted, Is.False, _runner.LastFailure?.Message);
            Assert.That((await _runner.StopScenarioAsync()).Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
        }

        [Test]
        public async Task GoToFromANestedScenarioPastTheLimit_FailsAtTheNestedScenario()
        {
            SetGoToLimit(1);
            TextScenario caller = AddText("Caller", "@nest Nested");
            AddText("Nested", "@set Passes+=1\n@goto Caller");
            LogAssert.Expect(LogType.Error, new Regex(LimitError));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(caller);

            Assert.That(result.Message, Does.StartWith("Scenario 'Nested' goes to 'Caller'"));
            Assert.That((result.LastScenarioId, result.CommandIndex), Is.EqualTo(("Nested", 1)));
        }

        [Test]
        public async Task LineReadAfterFastForwardStops_RestartsTheGoToCount()
        {
            SetGoToLimit(2);
            TextScenario loop = AddText("Loop", "NAR: Unread\n@goto Loop");
            _runner.OnBeforeCommandExecute += (_, _, command) =>
            {
                if (command is CommandTextDialogue) _runner.TriggerFastForward();
            };

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(loop).AsTask();
            for (int pass = 0; pass < 10; pass++)
            {
                _runner.StopFastForward();
                ReadLine();
            }

            Assert.That(run.IsCompleted, Is.False, _runner.LastFailure?.Message);
            await _runner.StopScenarioAsync();
        }

        [Test]
        public async Task FastForwardedLines_DoNotRestartTheGoToCount()
        {
            SetGoToLimit(5);
            TextScenario loop = AddText("Loop", "NAR: Skipped\n@goto Loop");
            LogAssert.Expect(LogType.Error, new Regex(LimitError));

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(loop).AsTask();
            _runner.TriggerFastForward();
            for (int pass = 0; pass < 6; pass++) ReadLine();

            Assert.That(run.IsCompleted, Is.True);
            Assert.That((await run).ExecutionMode, Is.EqualTo("fast-forward"));
        }

        [Test]
        public async Task LineWhoseCallbackCompletesAtOnce_DoesNotRestartTheGoToCount()
        {
            SetGoToLimit(5);
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            TextScenario loop = AddText("Loop", "NAR: Shown and gone\n@goto Loop");
            LogAssert.Expect(LogType.Error, new Regex(LimitError));

            Assert.That((await _runner.PlayScenarioAsync(loop)).Status, Is.EqualTo(ScenarioRunStatus.Failed));
        }

        [Test]
        public async Task ChoiceThePlayerAnswersDuringFastForward_RestartsTheGoToCount()
        {
            SetGoToLimit(2);
            TextScenario hub = AddHubAndTopic("@set Asked+=1");

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(hub).AsTask();
            _runner.TriggerFastForward();
            for (int pass = 0; pass < 10; pass++) PickOption("Ask");
            PickOption("Leave");

            ScenarioRunResult result = await run;
            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
        }

        [Test]
        public async Task GameCommandThatRestartsTheGoToCountAfterItsPlayerWait_LoopsPastTheLimit()
        {
            SetGoToLimit(2);
            SoScenario shop = AddShopAndStreet(restartsGoToCount: true);

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(shop).AsTask();
            for (int visit = 0; visit < 6; visit++) CloseShopScreen();

            ScenarioRunResult result = await run;
            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_runner.Blackboard.GetInt("Passes"), Is.EqualTo(6));
        }

        [Test]
        public async Task GameCommandThatWaitsWithoutRestartingTheGoToCount_FailsOnceTheLimitIsPassed()
        {
            SetGoToLimit(2);
            SoScenario shop = AddShopAndStreet(restartsGoToCount: false);
            LogAssert.Expect(LogType.Error, new Regex(LimitError));

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(shop).AsTask();
            CloseShopScreen();
            CloseShopScreen();

            Assert.That(run.IsCompleted, Is.True);
            Assert.That((await run).Message, Does.StartWith("Scenario 'Shop' goes to 'Street' after 2 " + LimitError));
        }

        [Test]
        public async Task PreviewSetupLoopThatNeverReachesItsSelection_FailsOnceTheLimitIsPassed()
        {
            SetGoToLimit(5);
            SoScenario ping = AddAsset("Ping",
                Set("Passes+=1"),
                new GoToBeforePassCommand { TargetScenarioId = "Pong", FirstPassThatStays = int.MaxValue },
                new CallbackCommand(() => { }));
            AddAsset("Pong", new CommandGoToScenario { TargetScenarioId = "Ping" });
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(2);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            int failures = 0;
            _runner.OnExecutionFailed += _ => failures++;
            LogAssert.Expect(LogType.Error, new Regex(LimitError));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(ping, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(result.ExecutionMode, Is.EqualTo("preview-setup"));
            Assert.That(result.Message, Does.StartWith("Scenario 'Pong' goes to 'Ping' after 5 " + LimitError));
            Assert.That(_started, Has.Count.EqualTo(6));
            Assert.That(failures, Is.EqualTo(1));
        }

        [TestCase("@goto Pong")]
        [TestCase("@branch if:\"Passes > 0\" true:Pong false:Pong")]
        public async Task PreviewSetup_BlocksAStepAfterAGoToInTheSameScenario(string goTo)
        {
            TextScenario ping = AddText("Ping", goTo + "\nNAR: Never reached");
            AddText("Pong", "@goto Ping");
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;

            ScenarioRunResult result = await _runner.PlayScenarioAsync(ping, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.PreviewSetupBlocked));
            Assert.That(result.Message, Does.Contain("leaves the root selection unreachable"));
            Assert.That(_started, Is.EqualTo(new[] { "Ping" }));
        }

        [Test]
        public async Task PreviewSetup_ReachesASelectionOnALaterPassOfALoop()
        {
            int selectedRuns = 0;
            SoScenario root = AddAsset("Root",
                Set("Passes+=1"),
                new GoToBeforePassCommand { TargetScenarioId = "Aside", FirstPassThatStays = 2 },
                new CallbackCommand(() => selectedRuns++));
            AddAsset("Aside", new CommandGoToScenario { TargetScenarioId = "Root" });
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(2);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;

            ScenarioRunResult result = await _runner.PlayScenarioAsync(root, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_runner.Blackboard.GetInt("Passes"), Is.EqualTo(2));
            Assert.That(selectedRuns, Is.EqualTo(1));
        }

        [Test]
        public async Task PreviewSetup_BlocksAStepAfterALoopingChoiceOnceThePickIsKnown()
        {
            TextScenario hub = AddText("Hub", "@choice label:Ask target:Topic\n\nNAR: Never reached");
            AddText("Topic", "@goto Hub");
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            await _runner.PlayScenarioAsync(hub, options);
            ScenarioPreviewDecision answer = _runner.PendingPreviewChoice.Location.Clone();
            answer.TargetScenarioId = "Topic";
            answer.TargetType = ScenarioTargetType.TextScenario;
            options.PreviewDecisions.Add(answer);

            ScenarioRunResult result = await _runner.PlayScenarioAsync(hub, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.PreviewSetupBlocked));
            Assert.That(result.Message, Does.Contain("leaves the root selection unreachable"));
            Assert.That(_runner.PendingPreviewChoice, Is.Null);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task LoopBackToUnsavedEdits_PlaysTheEditsAgain(bool isInDatabase)
        {
            if (isInDatabase) AddText("Draft", "NAR: Saved line");
            AddText("Aside", "@goto Draft");
            TextScenario edits = new TextScenario("Draft", new List<CommandBase>(
                ScenarioTextParser.ParseDocument("NAR: Edited line\n@goto Aside", "Draft").Commands));
            if (!isInDatabase)
            {
                _database.TextScenarios.Remove("Aside");
                edits.Commands[1] = new CommandGoToTextScenario { TargetTextScenarioId = "Draft" };
            }

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(edits, ScenarioRunOptions.CreatePreview(0)).AsTask();
            ReadLine();

            Assert.That(run.IsCompleted, Is.False, _runner.LastFailure?.Message);
            Assert.That(_shownLine, Is.EqualTo("Edited line"));
            await _runner.StopScenarioAsync();
        }

        [Test]
        public async Task LoopBackToASavedScenarioReimportedDuringTheRun_PlaysTheNewTextAndCanBeSaved()
        {
            TextScenario loop = AddText("Loop", "NAR: Before\n@goto Loop");
            TextAsset reimported = new TextAsset("NAR: After\n@goto Loop") { name = "Loop" };
            _created.Add(reimported);

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(loop).AsTask();
            EditorUtility.CopySerialized(reimported, loop.SourceAsset);
            ReadLine();

            Assert.That(_shownLine, Is.EqualTo("After"));
            Assert.That((await _runner.CaptureStateAsync()).Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            await _runner.StopScenarioAsync();
            await run;
        }

        [Test]
        public async Task SaveAtTheSecondShowingOfAChoice_RestoresAndFailsWhereTheFirstRunFails()
        {
            SetGoToLimit(5);
            TextScenario hub = AddText("Hub", "@choice label:Ask target:Topic\n@choice label:Spin target:Ping");
            AddText("Topic", "@goto Hub");
            AddText("Ping", "@goto Pong");
            AddText("Pong", "@goto Ping");

            Task<ScenarioRunResult> played = _runner.PlayScenarioAsync(hub).AsTask();
            PickOption("Ask");
            SequencerState saved = await CaptureAsync();
            ScenarioRunResult playedResult = await FinishInThePingPongLoopAsync(played);

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(ThroughJson(saved)).AsTask();
            ScenarioRunResult restoredResult = await FinishInThePingPongLoopAsync(restored);

            Assert.That(playedResult.Message, Does.Contain(LimitError));
            Assert.That((restoredResult.Status, restoredResult.Message, restoredResult.LastScenarioId),
                Is.EqualTo((playedResult.Status, playedResult.Message, playedResult.LastScenarioId)));
        }

        [TestCase("Topic", true)]
        [TestCase("Exit", false)]
        public async Task SaveOfALoopedPick_RestoresOnlyWithItsRecordedTarget(string savedTarget, bool restores)
        {
            TextScenario hub = AddHubAndTopic();
            SequencerState saved = null;
            _runner.OnDecisionRecorded += decision =>
            {
                if (decision.VisitOrdinal == 2) saved = _runner.CaptureStateAsync().GetAwaiter().GetResult().State;
            };
            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(hub).AsTask();
            for (int pass = 0; pass < 3; pass++)
            {
                PickOption("Ask");
                ReadLine();
            }
            await _runner.StopScenarioAsync();
            await run;
            Assert.That(saved.CommandPhase, Is.EqualTo(ScenarioCommandPhase.Completed));
            saved.PickedChoiceTargetId = savedTarget;
            if (!restores) LogAssert.Expect(LogType.Error, new Regex("picked target does not match"));
            _started.Clear();

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(ThroughJson(saved)).AsTask();

            Assert.That(restored.IsCompleted, Is.EqualTo(!restores));
            Assert.That(_started, Is.EqualTo(restores ? new[] { "Hub", "Topic" } : Array.Empty<string>()));
            await _runner.StopScenarioAsync();
        }

        [Test]
        public async Task SaveAfterThreeHundredPasses_IsAtMostSixtyFourCharactersLongerThanAfterThree()
        {
            TextScenario hub = AddText("Hub",
                "@choice label:Ask target:Topic set:\"Asked+=1\" targettype:TextScenario\n@choice label:Shop target:Shop targettype:SoScenario");
            AddText("Topic", "NAR: Asked {Asked} times\n@choice label:Back target:Hub\n@choice label:More target:Topic");
            GameObject door = new GameObject("LoopDoor");
            _created.Add(door);
            AddAsset("Shop",
                new CommandSetGameObject { Target = door, IsActive = false },
                new CommandTextInput { VariableKey = "Bought", DefaultText = "Map" },
                new CommandSetGameObject { Target = door, IsActive = true },
                new CommandGoToTextScenario { TargetTextScenarioId = "Hub" });
            ScenarioRunOptions options = new ScenarioRunOptions { RandomSeed = 1u };

            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(hub, options).AsTask();
            Dictionary<int, int> lengths = new Dictionary<int, int>();
            for (int pass = 1; pass <= 300; pass++)
            {
                _runner.Stage.Show("NAR", "Idle", "Left");
                PickOption("Ask");
                ReadLine();
                PickOption("Back");
                PickOption("Shop");
                AnswerOpenRequest();
                if (pass != 3 && pass != 300) continue;
                SequencerState saved = await CaptureAsync();
                Assert.That(saved.SceneEffects, Has.Count.EqualTo(1));
                lengths[pass] = saved.ToJson().Length;
            }

            TestContext.WriteLine($"Save length after 3 passes: {lengths[3]}, after 300 passes: {lengths[300]}");
            Assert.That(lengths[300] - lengths[3], Is.LessThanOrEqualTo(64));
            Assert.That(_runner.DecisionHistory.Select(decision => (decision.ScenarioId, decision.TargetScenarioId, decision.VisitOrdinal)),
                Is.EqualTo(new[] { ("Topic", "Hub", 299), ("Hub", "Shop", 599) }));
            await _runner.StopScenarioAsync();
            await run;
        }

        [Test]
        public async Task SavedHistoryWithEveryPick_KeepsTheLatestPickOfEachChoice()
        {
            TextScenario hub = AddHubAndTopic();
            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(hub).AsTask();
            SequencerState saved = await CaptureAsync();
            await _runner.StopScenarioAsync();
            await run;
            saved.EngineVersion = "0.5.0";
            for (int visit = 0; visit < 3; visit++)
                saved.DecisionHistory.Add(new ScenarioDecision { ScenarioId = "Hub", VisitOrdinal = visit, TargetScenarioId = "Topic" });
            saved.DecisionHistory.Insert(1, new ScenarioDecision { ScenarioId = "Exit", TargetScenarioId = "Hub" });

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(ThroughJson(saved)).AsTask();

            Assert.That(_runner.DecisionHistory.Select(decision => (decision.ScenarioId, decision.VisitOrdinal)),
                Is.EqualTo(new[] { ("Exit", 0), ("Hub", 2) }));
            PickOption("Leave");
            Assert.That(_runner.DecisionHistory.Last().VisitOrdinal, Is.EqualTo(3));
            await restored;
        }

        [Test]
        public async Task PickOfADeletedScenarioWhoseIdARenameTook_DoesNotReplaceTheRenamedScenariosPick()
        {
            TextScenario hub = AddHubAndTopic();
            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(hub).AsTask();
            SequencerState saved = await CaptureAsync();
            await _runner.StopScenarioAsync();
            await run;
            saved.DecisionHistory.Add(new ScenarioDecision { ScenarioId = "Market", TargetScenarioId = "Topic" });
            saved.DecisionHistory.Add(new ScenarioDecision { ScenarioId = "Deleted", TargetScenarioId = "Exit" });
            _database.RecordRename("Market", "Deleted");

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(saved).AsTask();

            ScenarioDecision kept = _runner.DecisionHistory.Single();
            Assert.That((kept.ScenarioId, kept.TargetScenarioId), Is.EqualTo(("Deleted", "Topic")));
            await _runner.StopScenarioAsync();
            await restored;
        }

        [Test]
        public void RunnerSavedWithTheOldFieldName_KeepsItsLimit()
        {
            const string path = "Assets/__GoToLimitTest.prefab";
            GameObject source = new GameObject("Runner Saved By 0.5.0");
            _created.Add(source);
            ScenarioRunner savedRunner = source.AddComponent<ScenarioRunner>();
            SetGoToLimit(7, savedRunner);
            try
            {
                PrefabUtility.SaveAsPrefabAsset(source, path);
                string yaml = File.ReadAllText(path);
                Assert.That(yaml, Does.Contain("_maxGoTosBetweenPlayerWaits: 7"));
                File.WriteAllText(path, yaml.Replace("_maxGoTosBetweenPlayerWaits", "_maxFlowTransitionsPerRun"));
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(prefab.GetComponent<ScenarioRunner>().MaxGoTosBetweenPlayerWaits, Is.EqualTo(7));
            }
            finally
            {
                AssetDatabase.DeleteAsset(path);
            }
        }

        private async Task<ScenarioRunResult> FinishInThePingPongLoopAsync(Task<ScenarioRunResult> run)
        {
            PickOption("Ask");
            _started.Clear();
            LogAssert.Expect(LogType.Error, new Regex(LimitError));
            PickOption("Spin");
            Assert.That(_started, Is.EqualTo(new[] { "Ping", "Pong", "Ping", "Pong", "Ping" }));
            return await run;
        }

        private async Task<SequencerState> CaptureAsync()
        {
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            return capture.State;
        }

        private static SequencerState ThroughJson(SequencerState state)
        {
            Assert.That(SequencerState.TryReadJson(state.ToJson(), out SequencerState read, out string error), Is.True, error);
            return read;
        }

        private TextScenario AddHubAndTopic(string topicLine = "NAR: An answer")
        {
            TextScenario hub = AddText("Hub", "@choice label:Ask id:Ask target:Topic set:\"Asked+=1\"\n@choice label:Leave id:Leave target:Exit");
            AddText("Topic", topicLine + "\n@goto Hub");
            AddText("Exit", "@log msg:Done");
            return hub;
        }

        private SoScenario AddShopAndStreet(bool restartsGoToCount)
        {
            SoScenario shop = AddAsset("Shop",
                Set("Passes+=1"),
                new ShopScreenCommand
                {
                    ShowScreen = ct =>
                    {
                        _openShopScreen = new UniTaskCompletionSource();
                        return _openShopScreen.Task.AttachExternalCancellation(ct);
                    },
                    RestartsGoToCount = restartsGoToCount,
                },
                new GoToBeforePassCommand { TargetScenarioId = "Street", FirstPassThatStays = 6 });
            AddAsset("Street", new CommandGoToScenario { TargetScenarioId = "Shop" });
            return shop;
        }

        private void CloseShopScreen()
        {
            UniTaskCompletionSource screen = _openShopScreen;
            _openShopScreen = null;
            Assert.That(screen, Is.Not.Null, "The shop screen is not open. " + _runner.LastFailure?.Message);
            screen.TrySetResult();
        }

        private void ReadLine()
        {
            UniTaskCompletionSource line = _openLine;
            _openLine = null;
            Assert.That(line, Is.Not.Null, "No dialogue line is open. " + _runner.LastFailure?.Message);
            line.TrySetResult();
        }

        private void PickOption(string label)
        {
            UniTaskCompletionSource<int> choice = _openChoice;
            _openChoice = null;
            Assert.That(choice, Is.Not.Null, "No choice is open. " + _runner.LastFailure?.Message);
            Assert.That(_shownOptions, Does.Contain(label));
            choice.TrySetResult(Array.IndexOf(_shownOptions, label));
        }

        private void AnswerOpenRequest()
        {
            if (_openLine != null) ReadLine();
            else if (_openChoice != null) PickOption(_shownOptions[0]);
            else
            {
                UniTaskCompletionSource<string> input = _openInput;
                _openInput = null;
                Assert.That(input, Is.Not.Null, "Nothing waits for the player. " + _runner.LastFailure?.Message);
                input.TrySetResult("Typed");
            }
        }

        private TextScenario AddText(string id, string source)
        {
            TextAsset asset = new TextAsset(source) { name = id };
            _created.Add(asset);
            _database.TextScenarios.Add(id, asset);
            TextScenario scenario = _database.GetTextScenario(id);
            Assert.That(scenario, Is.Not.Null);
            return scenario;
        }

        private SoScenario AddAsset(string id, params CommandBase[] commands)
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            _database.SoScenarios.Add(id, scenario);
            return scenario;
        }

        private static CommandSetVariable Set(string assignments)
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(assignments, out List<VariableAssignment> parsed, out string error),
                Is.True, error);
            return new CommandSetVariable { Assignments = parsed };
        }

        private void SetGoToLimit(int limit, ScenarioRunner runner = null)
        {
            using SerializedObject serialized = new SerializedObject(runner == null ? _runner : runner);
            serialized.FindProperty("_maxGoTosBetweenPlayerWaits").intValue = limit;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private sealed class ShopScreenCommand : CommandBase
        {
            public Func<CancellationToken, UniTask> ShowScreen;
            public bool RestartsGoToCount;

            public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
            {
                await ShowScreen(ct);
                if (RestartsGoToCount) scenarioRunner.RestartGoToCountAfterPlayerWait();
            }
        }

        [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
        private sealed class GoToBeforePassCommand : CommandBase
        {
            public string TargetScenarioId;
            public int FirstPassThatStays;

            public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
            {
                if (scenarioRunner.Blackboard.GetInt("Passes") < FirstPassThatStays &&
                    !scenarioRunner.RequestGoToScenario(TargetScenarioId, this))
                    Fail("the target was not found.");
                return UniTask.CompletedTask;
            }
        }
    }
}
