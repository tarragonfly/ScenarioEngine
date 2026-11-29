using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEngine;
using UnityEngine.TestTools;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class SavedFrameRestoreTests
    {
        private readonly List<Object> _created = new List<Object>();
        private readonly List<string> _played = new List<string>();
        private ScenarioRunner _runner;
        private ScenarioDatabase _database;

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
            _database.InferredVariables.Add(new InferredVariable { Key = "Gold", Type = VariableType.Int });
            _database.InferredVariables.Add(new InferredVariable { Key = "SavedFlag", Type = VariableType.Bool });
            _database.InferredVariables.Add(new InferredVariable { Key = "ChildReturned", Type = VariableType.Bool });
            _runner.Database = _database;
            _runner.SetCommandPreparer(new EmptyCommandPreparer());
        }

        [TearDown]
        public void TearDown()
        {
            for (int index = _created.Count - 1; index >= 0; index--)
            {
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            }

            _created.Clear();
            _played.Clear();
        }

        [Test]
        public async Task BranchConditionChangedAfterItRan_RestoresIntoTheSavedBranch()
        {
            NewScenario("Shop", Line("In the shop"));
            NewScenario("Poor", Set("Gold=20"), new CommandNestScenario { TargetScenarioId = "Shop" }, Line("Leaving poor"));
            NewScenario("Rich", Line("Rich"));
            SoScenario root = NewScenario("Root", Set("Gold=5"),
                new CommandNestScenarioBranch
                {
                    Condition = new ConditionGroup { Expression = "Gold < 10" },
                    ScenarioIdIfTrue = "Poor",
                    ScenarioIdIfFalse = "Rich",
                },
                Line("Back in root"));
            SequencerState saved = await SaveAtLineAsync(root, "In the shop", 1);
            Assert.That(saved.CallStack.Select(frame => frame.ScenarioId), Is.EqualTo(new[] { "Root", "Poor", "Shop" }));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the shop", "Leaving poor", "Back in root" }));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(20));
        }

        [Test]
        public async Task ScenarioNestedBeforeAndAfterAGoTo_RestoresTheSecondVisit()
        {
            NewScenario("Child", Line("Child"));
            NewScenario("Second", new CommandNestScenario { TargetScenarioId = "Child" }, Line("After the second child"));
            SoScenario root = NewScenario("Root", new CommandNestScenario { TargetScenarioId = "Child" },
                new CommandGoToScenario { TargetScenarioId = "Second" });
            SequencerState saved = await SaveAtLineAsync(root, "Child", 2);
            Assert.That(saved.CallStack.Select(frame => frame.ScenarioId), Is.EqualTo(new[] { "Second", "Child" }));
            Assert.That(saved.CallStack[1].InvocationOrdinal, Is.EqualTo(1));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Child", "After the second child" }));
        }

        [Test]
        public async Task SetGameObjectBeforeTheSavedLine_IsReappliedFromTheSaveWithoutRunningAgain()
        {
            GameObject hall = new GameObject("Hall");
            _created.Add(hall);
            GameObject door = new GameObject("Door");
            door.transform.SetParent(hall.transform);
            int commandRuns = 0;
            SoScenario root = NewScenario("Root", new CommandSetGameObject { Target = door, IsActive = false },
                new CallbackCommand(() => commandRuns++), Line("Checkpoint"));
            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);
            Assert.That(saved.SceneEffects.Single().Key, Is.EqualTo(SceneObjectPath.SceneIdentity(door.scene) + "/Hall/Door"));
            Assert.That(saved.SceneEffects.Single().Data, Is.EqualTo("false"));
            door.SetActive(true);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(door.activeSelf, Is.False);
            Assert.That(commandRuns, Is.EqualTo(1));
        }

        [Test]
        public async Task SceneEffectOfAMissingCommandType_IsSkippedAndKeptInTheNextSave()
        {
            SoScenario root = NewScenario("Root", Line("Checkpoint"));
            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);
            saved.SceneEffects.Add(new SavedSceneEffect { CommandTypeName = "Missing.Command, Missing.Assembly", Key = "Gone", Data = "x" });
            UniTaskCompletionSource checkpoint = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => checkpoint.Task.AttachExternalCancellation(ct);
            LogAssert.Expect(LogType.Warning, new Regex("skipped the saved scene effect 'Gone'"));

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(saved).AsTask();
            ScenarioStateCaptureResult resaved = await _runner.CaptureStateAsync();
            checkpoint.TrySetResult();

            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(resaved.State.SceneEffects.Select(effect => effect.Key), Is.EqualTo(new[] { "Gone" }));
        }

        [Test]
        public async Task SetGameObjectWhosePathIsShared_FailsWithoutChangingTheObject()
        {
            NewSceneObject("Door", NewSceneObject("Panel"));
            GameObject secondDoor = NewSceneObject("Door", NewSceneObject("Panel"));
            SoScenario root = NewScenario("Root", new CommandSetGameObject { Target = secondDoor, IsActive = false });
            LogAssert.Expect(LogType.Error, new Regex("2 objects named 'Panel' share its path"));
            LogAssert.Expect(LogType.Error, new Regex("2 objects named 'Panel' share its path"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(root);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(secondDoor.activeSelf, Is.True);
        }

        [Test]
        public void SceneObjectPath_NamesTheSceneAndFindsOnlyInIt()
        {
            GameObject lamp = NewSceneObject("Lamp");
            Assert.That(SceneObjectPath.TryWrite(lamp.transform, out string path, out string writeProblem), Is.True, writeProblem);
            string sceneIdentity = SceneObjectPath.SceneIdentity(lamp.scene);
            string otherScenePath = "Other Scene" + path.Substring(sceneIdentity.Length);

            Assert.That(path, Is.EqualTo(sceneIdentity + "/Lamp"));
            Assert.That(SceneObjectPath.TryFind(path, out Transform found, out _), Is.True);
            Assert.That(found, Is.SameAs(lamp.transform));
            Assert.That(SceneObjectPath.TryFind(otherScenePath, out _, out string problem), Is.False);
            Assert.That(problem, Does.Contain("'Other Scene' is not loaded"));
        }

        [Test]
        public void SceneObjectPath_RoundTripsNamesWithSeparatorsAndRejectsAmbiguousNames()
        {
            GameObject odd = NewSceneObject("Hall/North #2");
            GameObject twin = NewSceneObject("Twin");
            NewSceneObject("Twin");
            string sceneName = odd.scene.name;
            Assert.That(SceneObjectPath.TryWrite(odd.transform, out string path, out string problem), Is.True, problem);

            Assert.That(SceneObjectPath.TryFind(path, out Transform found, out problem), Is.True, problem);
            Assert.That(found, Is.SameAs(odd.transform));
            Assert.That(SceneObjectPath.TryWrite(twin.transform, out _, out problem), Is.False);
            Assert.That(problem, Does.Contain("2 objects named 'Twin' share its path"));
            Assert.That(SceneObjectPath.TryFind(sceneName + "/Twin", out _, out problem), Is.False);
            Assert.That(problem, Does.Contain("2 objects are named 'Twin'"));
        }

        [Test]
        public async Task SceneEffectWhoseTargetIsGone_RejectsTheRestoreBeforeAnyLinePlays()
        {
            GameObject door = NewSceneObject("Door");
            SoScenario root = NewScenario("Root", new CommandSetGameObject { TargetName = "Door", IsActive = false }, Line("Checkpoint"));
            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);
            Object.DestroyImmediate(door);
            LogAssert.Expect(LogType.Error, new Regex("can't be applied"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(restored.Message, Does.Contain("can't be applied"));
            Assert.That(_played, Is.Empty);
        }

        [Test]
        public async Task SceneEffectWhoseTargetWasDestroyedBeforeTheSave_IsLeftOutOfTheSave()
        {
            GameObject crate = NewSceneObject("Crate");
            SoScenario root = NewScenario("Root", new CommandSetGameObject { TargetName = "Crate", IsActive = false },
                new CallbackCommand(() => Object.DestroyImmediate(crate)), Line("Checkpoint"));

            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(saved.SceneEffects, Is.Empty);
            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
        }

        [Test]
        public async Task SceneEffectLeftOutOfOneSave_ComesBackOnceItsPathIsUniqueAgain()
        {
            GameObject door = NewSceneObject("Door");
            UniTaskCompletionSource firstLine = new UniTaskCompletionSource();
            UniTaskCompletionSource secondLine = new UniTaskCompletionSource();
            SoScenario root = NewScenario("Root", new CommandSetGameObject { Target = door, IsActive = false },
                Line("First"), Line("Second"));
            _runner.OnDialogueRequested = (_, _, line, ct) =>
                (line == "First" ? firstLine : secondLine).Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            GameObject twin = NewSceneObject("Door");
            LogAssert.Expect(LogType.Warning, new Regex("is left out of this save"));

            ScenarioStateCaptureResult whileShared = await _runner.CaptureStateAsync();
            Object.DestroyImmediate(twin);
            firstLine.TrySetResult();
            ScenarioStateCaptureResult afterwards = await _runner.CaptureStateAsync();
            secondLine.TrySetResult();
            await active;

            Assert.That(whileShared.State.SceneEffects, Is.Empty);
            Assert.That(afterwards.State.SceneEffects, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task CommandThatRecordsAnEffectWithoutApplyingIt_FailsWhenItRecords()
        {
            CallbackCommand recorder = null;
            recorder = new CallbackCommand((runner, _) =>
            {
                runner.RecordSceneEffect(recorder, "key", "data", null);
                return UniTask.CompletedTask;
            });
            SoScenario root = NewScenario("Root", recorder);
            LogAssert.Expect(LogType.Error, new Regex("does not override ApplySavedSceneEffectAsync"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(root);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
        }

        [Test]
        public async Task SavedEffectOfACommandWithoutAnApplyOverride_FailsTheRestoreBeforeAnyEffectApplies()
        {
            SequencerState saved = await SaveWithRecordingEffectsAsync(("first", "apply"));
            saved.SceneEffects.Insert(0, new SavedSceneEffect
            {
                CommandTypeName = typeof(CommandLog).FullName + ", " + typeof(CommandLog).Assembly.GetName().Name,
                Key = "log",
            });
            LogAssert.Expect(LogType.Error, new Regex("does not override ApplySavedSceneEffectAsync"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(RecordingEffectCommand.AppliedKeys, Is.Empty);
            Assert.That(_played, Is.Empty);
        }

        [TestCase("Right", "does not match the recorded decision")]
        [TestCase("Missing", "does not match the recorded decision")]
        public async Task CompletedChoiceSaveWithAnotherPick_IsRejected(string picked, string expectedProblem)
        {
            NewScenario("Left", Line("Left"));
            NewScenario("Right", Line("Right"));
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "GoLeft", Label = "Left", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Left" });
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "GoRight", Label = "Right", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Right" });
            SoScenario root = NewScenario("Root", choice);
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            ScenarioStateCaptureResult capture = null;
            _runner.OnDecisionRecorded += _ => capture = _runner.CaptureStateAsync().GetAwaiter().GetResult();
            await _runner.PlayScenarioAsync(root);
            Assert.That(capture.State.PickedChoiceTargetId, Is.EqualTo("Left"));
            capture.State.PickedChoiceTargetId = picked;
            LogAssert.Expect(LogType.Error, new Regex(expectedProblem));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(restored.Message, Does.Contain(expectedProblem));
            Assert.That(_played, Is.Empty);
        }

        [Test]
        public async Task OlderSaveLoadedInTheSameScene_PutsBackObjectsChangedAfterIt()
        {
            GameObject gate = NewSceneObject("Gate");
            SoScenario root = NewScenario("Root", Line("Before"),
                new CommandSetGameObject { Target = gate, IsActive = false }, Line("After"));
            ScenarioStateCaptureResult earlier = null;
            UniTaskCompletionSource after = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, line, ct) =>
            {
                if (line == "Before") earlier = _runner.CaptureStateAsync(ct).GetAwaiter().GetResult();
                return line == "After" ? after.Task.AttachExternalCancellation(ct) : UniTask.CompletedTask;
            };
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            Assert.That(gate.activeSelf, Is.False);
            bool gateActiveWhenRestored = false;
            UniTaskCompletionSource restoredLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) =>
            {
                gateActiveWhenRestored = gate.activeSelf;
                return restoredLine.Task.AttachExternalCancellation(ct);
            };

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(earlier.State).AsTask();
            await active;
            await _runner.StopScenarioAsync();
            await restored;

            Assert.That(earlier.State.SceneEffects, Is.Empty);
            Assert.That(gateActiveWhenRestored, Is.True);
        }

        [Test]
        public async Task RevertThatFailsWhileAPathIsShared_IsRetriedByTheNextRestore()
        {
            GameObject gate = NewSceneObject("Gate");
            SoScenario root = NewScenario("Root", Line("Before"),
                new CommandSetGameObject { Target = gate, IsActive = false }, Line("After"));
            ScenarioStateCaptureResult earlier = null;
            _runner.OnDialogueRequested = (_, _, line, ct) =>
            {
                if (line == "Before") earlier = _runner.CaptureStateAsync(ct).GetAwaiter().GetResult();
                return line == "After" ? UniTask.Never(ct) : UniTask.CompletedTask;
            };
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            _runner.OnDialogueRequested = (_, _, _, ct) => UniTask.Never(ct);
            GameObject twin = NewSceneObject("Gate");
            LogAssert.Expect(LogType.Warning, new Regex("keeps it for a later restore"));

            Task<ScenarioRunResult> whileShared = _runner.RestoreStateAsync(earlier.State).AsTask();
            await active;
            bool gateActiveWhileShared = gate.activeSelf;
            await _runner.StopScenarioAsync();
            await whileShared;
            Object.DestroyImmediate(twin);
            Task<ScenarioRunResult> afterwards = _runner.RestoreStateAsync(earlier.State).AsTask();
            bool gateActiveAfterwards = gate.activeSelf;
            await _runner.StopScenarioAsync();
            await afterwards;

            Assert.That(gateActiveWhileShared, Is.False);
            Assert.That(gateActiveAfterwards, Is.True);
        }

        [Test]
        public async Task ObjectReplacedAtTheSamePath_RecordsItsOwnBaseline()
        {
            GameObject firstGate = NewSceneObject("Gate");
            firstGate.SetActive(false);
            GameObject secondGate = null;
            SoScenario root = NewScenario("Root",
                new CommandSetGameObject { Target = firstGate, IsActive = true },
                new CallbackCommand(() =>
                {
                    Object.DestroyImmediate(firstGate);
                    secondGate = NewSceneObject("Gate");
                }),
                new CommandSetGameObject { TargetName = "Gate", IsActive = false },
                Line("Checkpoint"));

            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);

            Assert.That(secondGate.activeSelf, Is.False);
            Assert.That(saved.SceneEffects.Single().BaselineData, Is.EqualTo("true"));
        }

        [Test]
        public async Task RestoreStoppedInsideAnEffect_KeepsTheEffectItWasReplacing()
        {
            RecordingEffectCommand.AppliedKeys.Clear();
            SoScenario root = NewScenario("Root", new RecordingEffectCommand { RecordedKey = "lamp" }, Line("Checkpoint"));
            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);
            saved.SceneEffects.Single().Data = "stop-before-apply";

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(RecordingEffectCommand.AppliedKeys, Is.Empty);
            SoScenario next = NewScenario("Next", Line("Next checkpoint"));
            SequencerState nextSave = await SaveAtLineAsync(next, "Next checkpoint", 1);
            Assert.That(nextSave.SceneEffects.Single().Data, Is.EqualTo("apply"));
        }

        [Test]
        public async Task RevertWhosePathNowPointsAtAReplacement_ChangesNeitherObjectAndKeepsTheEffect()
        {
            GameObject gate = NewSceneObject("Gate");
            SoScenario root = NewScenario("Root", Line("Before"),
                new CommandSetGameObject { TargetName = "Gate", IsActive = false }, Line("After"));
            SequencerState earlier = PlayPastTheFirstLineAndSaveThere(root);
            gate.name = "Old Gate";
            GameObject replacement = NewSceneObject("Gate");
            replacement.SetActive(false);
            LogAssert.Expect(LogType.Warning, new Regex("keeps it for a later restore"));

            await RestoreAndStopAtTheSavedLineAsync(earlier);

            Assert.That(gate.activeSelf, Is.False);
            Assert.That(replacement.activeSelf, Is.False);
        }

        [Test]
        public async Task ObjectChangedByTwoCommandTypes_IsRevertedToItsFirstValue()
        {
            GameObject gate = NewSceneObject("Gate");
            SoScenario root = NewScenario("Root", Line("Before"),
                new CommandSetGameObject { Target = gate, IsActive = false },
                new SetGameObjectAgainCommand { Target = gate, IsActive = true },
                new CommandSetGameObject { Target = gate, IsActive = false },
                Line("After"));
            SequencerState earlier = PlayPastTheFirstLineAndSaveThere(root);
            Assert.That(gate.activeSelf, Is.False);

            await RestoreAndStopAtTheSavedLineAsync(earlier);

            Assert.That(gate.activeSelf, Is.True);
        }

        [Test]
        public async Task NewerRevertThatFails_KeepsOlderRevertsOfTheSameKeyPending()
        {
            RecordingEffectCommand.AppliedEffects.Clear();
            SoScenario root = NewScenario("Root", Line("Before"),
                new RecordingEffectCommand { RecordedKey = "lamp", RecordedData = "off", RecordedBaseline = "on" },
                new SecondRecordingEffectCommand { RecordedKey = "lamp", RecordedData = "on", RecordedBaseline = "fail" },
                Line("After"));
            SequencerState earlier = PlayPastTheFirstLineAndSaveThere(root);
            LogAssert.Expect(LogType.Warning, new Regex("keeps it for a later restore"));

            await RestoreAndStopAtTheSavedLineAsync(earlier);

            Assert.That(RecordingEffectCommand.AppliedEffects, Is.EqualTo(new[] { "SecondRecordingEffectCommand:fail" }));
        }

        [Test]
        public async Task SaveMadeWhileARevertIsPending_LeavesThatEffectOut()
        {
            GameObject gate = NewSceneObject("Gate");
            SoScenario root = NewScenario("Root", Line("Before"),
                new CommandSetGameObject { TargetName = "Gate", IsActive = false }, Line("After"));
            SequencerState earlier = PlayPastTheFirstLineAndSaveThere(root);
            GameObject twin = NewSceneObject("Gate");
            LogAssert.Expect(LogType.Warning, new Regex("keeps it for a later restore"));
            UniTaskCompletionSource reachedSavedLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) =>
            {
                reachedSavedLine.TrySetResult();
                return UniTask.Never(ct);
            };

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(earlier).AsTask();
            await reachedSavedLine.Task;
            Object.DestroyImmediate(twin);
            ScenarioStateCaptureResult autosave = await _runner.CaptureStateAsync();
            await _runner.StopScenarioAsync();
            await restored;

            Assert.That(gate.activeSelf, Is.False);
            Assert.That(autosave.State.SceneEffects, Is.Empty);
        }

        [Test]
        public async Task RestoreStoppedAfterAnEffectChangedTheScene_KeepsThatEffect()
        {
            SequencerState saved = await SaveWithRecordingEffectsAsync(("lamp", "apply-then-stop"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(RecordingEffectCommand.AppliedKeys, Is.EqualTo(new[] { "lamp" }));
            Assert.That(await EffectKeysSavedByTheNextRunAsync(), Is.EqualTo(new[] { "lamp" }));
        }

        [Test]
        public async Task EffectThatFailsAfterChangingTheScene_StaysInLaterSaves()
        {
            SequencerState saved = await SaveWithRecordingEffectsAsync(("lamp", "apply-then-fail"));
            LogAssert.Expect(LogType.Error, new Regex("can't be applied"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(await EffectKeysSavedByTheNextRunAsync(), Is.EqualTo(new[] { "lamp" }));
        }

        [Test]
        public async Task RevertStoppedAfterChangingTheScene_IsNotSavedAgain()
        {
            RecordingEffectCommand.AppliedKeys.Clear();
            SoScenario root = NewScenario("Root", Line("Before"),
                new RecordingEffectCommand { RecordedKey = "lamp", RecordedData = "apply", RecordedBaseline = "apply-then-stop" },
                Line("After"));
            SequencerState earlier = PlayPastTheFirstLineAndSaveThere(root);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(earlier);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(RecordingEffectCommand.AppliedKeys, Is.EqualTo(new[] { "lamp" }));
            Assert.That(await EffectKeysSavedByTheNextRunAsync(), Is.Empty);
        }

        [Test]
        public async Task SceneEffectCheck_ReadsTheSavedBlackboard()
        {
            _runner.Blackboard.SetBool("SavedFlag", true);
            SequencerState saved = await SaveWithRecordingEffectsAsync(("first", "needs-saved-flag"));
            _runner.Blackboard.SetBool("SavedFlag", false);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(RecordingEffectCommand.AppliedKeys, Is.EqualTo(new[] { "first" }));
        }

        [Test]
        public async Task SceneEffectWhoseCommandCannotBePrepared_IsLeftOutOfTheSave()
        {
            RecordingEffectCommand.AppliedKeys.Clear();
            ThrowingCommandPreparer preparer = new ThrowingCommandPreparer();
            _runner.SetCommandPreparer(preparer);
            SoScenario root = NewScenario("Root", new RecordingEffectCommand { RecordedKey = "kept" }, Line("Checkpoint"));
            UniTaskCompletionSource checkpoint = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => checkpoint.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            preparer.Throws = true;
            LogAssert.Expect(LogType.Warning, new Regex("could not be prepared"));

            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            preparer.Throws = false;
            checkpoint.TrySetResult();
            await active;

            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Assert.That(capture.State.SceneEffects, Is.Empty);
        }

        [Test]
        public async Task SaveChangedWhileTheActiveRunStops_IsRestoredAsItWasPassedIn()
        {
            GameObject door = NewSceneObject("Door");
            SoScenario root = NewScenario("Root", new CommandSetGameObject { Target = door, IsActive = false }, Line("Checkpoint"));
            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);
            door.SetActive(true);
            UniTaskCompletionSource cleanup = new UniTaskCompletionSource();
            SoScenario blocking = NewScenario("Blocking", new CallbackCommand(
                (_, ct) => UniTask.Delay(TimeSpan.FromSeconds(30), cancellationToken: ct), () => cleanup.Task));
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(blocking).AsTask();

            Task<ScenarioRunResult> restored = RestoreAndPlayEveryLineAsync(saved).AsTask();
            saved.SceneEffects[0].Data = "true";
            cleanup.TrySetResult();

            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(door.activeSelf, Is.False);
            await active;
        }

        [Test]
        public async Task SceneEffectThatFailsWhileApplying_StopsTheRestoreBeforeLaterEffectsAndLines()
        {
            SequencerState saved = await SaveWithRecordingEffectsAsync(("first", "fail"), ("second", "apply"));
            LogAssert.Expect(LogType.Error, new Regex("can't be applied"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(RecordingEffectCommand.AppliedKeys, Is.EqualTo(new[] { "first" }));
            Assert.That(_played, Is.Empty);
            Assert.That(await EffectKeysSavedByTheNextRunAsync(), Is.Empty);
        }

        [Test]
        public async Task RestoreStoppedDuringAnEffect_AppliesNoLaterEffect()
        {
            SequencerState saved = await SaveWithRecordingEffectsAsync(("first", "stop"), ("second", "apply"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(RecordingEffectCommand.AppliedKeys, Is.EqualTo(new[] { "first" }));
            Assert.That(_played, Is.Empty);
            Assert.That(await EffectKeysSavedByTheNextRunAsync(), Is.EqualTo(new[] { "first" }));
        }

        [Test]
        public async Task CustomNestingCommand_RunsItsCodeAfterTheRestoredChildReturns()
        {
            NewScenario("Child", Line("Inside"));
            SoScenario root = NewScenario("Root", new NestThenMarkCommand { ChildId = "Child" }, Line("After"));
            SequencerState saved = await SaveAtLineAsync(root, "Inside", 1);
            _runner.Blackboard.Clear();

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Inside", "After" }));
            Assert.That(_runner.Blackboard.GetBool("ChildReturned"), Is.True);
        }

        [Test]
        public async Task NestingCommandWithoutAResumeOverride_CannotBeSavedInsideItsChild()
        {
            NewScenario("Child", Line("Inside"));
            SoScenario root = NewScenario("Root",
                new CallbackCommand((runner, ct) => runner.ExecuteNestedScenarioAsync(runner.Database.GetScenario("Child"), ct)),
                Line("After"));
            UniTaskCompletionSource inside = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => inside.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();

            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            await _runner.StopScenarioAsync();
            await active;

            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.NotSaveableNow));
            Assert.That(capture.Message, Does.Contain("can't resume a saved nested scenario"));
        }

        [Test]
        public async Task ResumeOverrideThatNestsAnotherScenario_FailsTheRestore()
        {
            NewScenario("Child", Line("Inside"));
            int otherRuns = 0;
            NewScenario("Other", new CallbackCommand(() => otherRuns++));
            SoScenario root = NewScenario("Root", new NestThenMarkCommand { ChildId = "Child", ResumeChildId = "Other" }, Line("After"));
            SequencerState saved = await SaveAtLineAsync(root, "Inside", 1);
            LogAssert.Expect(LogType.Error, new Regex("'Child' had to be resumed here, but 'Other' was nested instead"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(otherRuns, Is.Zero);
            Assert.That(_played, Is.Empty);
        }

        [Test]
        public async Task PlayedTextScenario_RestoresIntoItAndComesBack()
        {
            TextAsset text = new TextAsset("NAR: Inside the played text");
            _created.Add(text);
            _database.TextScenarios.Add("PlayedText", text);
            SoScenario root = NewScenario("Root", new CommandPlayTextScenario { ScenarioAsset = text }, Line("After play"));
            SequencerState saved = await SaveAtLineAsync(root, "Inside the played text", 1);
            Assert.That(saved.CallStack.Select(frame => frame.ScenarioId), Is.EqualTo(new[] { "Root", "PlayedText" }));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Inside the played text", "After play" }));
        }

        [Test]
        public async Task ResumeSavedNest_FailsForAScenarioTheCommandDoesNotNest()
        {
            CommandChoice nestingChoice = new CommandChoice { NestsTarget = true };
            nestingChoice.Choices.Add(new ChoiceEntry { TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "A" });
            CommandChoice goToChoice = new CommandChoice { NestsTarget = false };
            goToChoice.Choices.Add(new ChoiceEntry { TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "A" });
            CommandBase[] commands =
            {
                new CommandNestScenario { TargetScenarioId = "A" },
                new CommandNestTextScenario { TargetTextScenarioId = "A" },
                new CommandNestScenarioBranch { ScenarioIdIfTrue = "A", ScenarioIdIfFalse = "B" },
                new CommandPlayTextScenario(),
                nestingChoice,
            };

            foreach (CommandBase command in commands)
            {
                await command.ResumeSavedNestAsync(_runner, "C", CancellationToken.None);
                Assert.That(command.HasError, Is.True, command.GetType().Name);
            }

            await goToChoice.ResumeSavedNestAsync(_runner, "A", CancellationToken.None);
            CommandGoToScenario goTo = new CommandGoToScenario { TargetScenarioId = "A" };
            await goTo.ResumeSavedNestAsync(_runner, "A", CancellationToken.None);
            Assert.That(goToChoice.HasError, Is.True);
            Assert.That(goTo.HasError, Is.True);
        }

        private async Task<SequencerState> SaveWithRecordingEffectsAsync(params (string Key, string Data)[] effects)
        {
            RecordingEffectCommand.AppliedKeys.Clear();
            SoScenario root = NewScenario("Root", Line("Checkpoint"));
            SequencerState saved = await SaveAtLineAsync(root, "Checkpoint", 1);
            Type commandType = typeof(RecordingEffectCommand);
            foreach ((string key, string data) in effects)
            {
                saved.SceneEffects.Add(new SavedSceneEffect
                {
                    CommandTypeName = commandType.FullName + ", " + commandType.Assembly.GetName().Name,
                    Key = key,
                    Data = data,
                });
            }

            return saved;
        }

        private SequencerState PlayPastTheFirstLineAndSaveThere(SoScenario root)
        {
            ScenarioStateCaptureResult earlier = null;
            _runner.OnDialogueRequested = (_, _, line, ct) =>
            {
                if (line != "Before") return UniTask.Never(ct);
                earlier = _runner.CaptureStateAsync(ct).GetAwaiter().GetResult();
                return UniTask.CompletedTask;
            };
            _runner.PlayScenarioAsync(root).Forget();
            Assert.That(earlier.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), earlier.Message);
            return earlier.State;
        }

        private async Task RestoreAndStopAtTheSavedLineAsync(SequencerState saved)
        {
            UniTaskCompletionSource reachedSavedLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) =>
            {
                reachedSavedLine.TrySetResult();
                return UniTask.Never(ct);
            };
            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(saved).AsTask();
            await reachedSavedLine.Task;
            await _runner.StopScenarioAsync();
            await restored;
        }

        private async Task<string[]> EffectKeysSavedByTheNextRunAsync()
        {
            SoScenario next = NewScenario("Next", Line("Next checkpoint"));
            SequencerState saved = await SaveAtLineAsync(next, "Next checkpoint", 1);
            return saved.SceneEffects.Select(effect => effect.Key).ToArray();
        }

        private GameObject NewSceneObject(string name, GameObject parent = null)
        {
            GameObject created = new GameObject(name);
            if (parent != null) created.transform.SetParent(parent.transform);
            else _created.Add(created);
            return created;
        }

        private async Task<SequencerState> SaveAtLineAsync(SoScenario root, string line, int occurrence)
        {
            int seen = 0;
            UniTaskCompletionSource savedLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, shownLine, ct) =>
            {
                if (shownLine != line || ++seen != occurrence) return UniTask.CompletedTask;
                return savedLine.Task.AttachExternalCancellation(ct);
            };
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await active;
            return capture.State;
        }

        private UniTask<ScenarioRunResult> RestoreAndPlayEveryLineAsync(SequencerState saved)
        {
            _runner.OnDialogueRequested = (_, _, shownLine, _) =>
            {
                _played.Add(shownLine);
                return UniTask.CompletedTask;
            };
            return _runner.RestoreStateAsync(saved);
        }

        private SoScenario NewScenario(string id, params CommandBase[] commands)
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            _database.SoScenarios.Add(id, scenario);
            return scenario;
        }

        private static CommandTextDialogue Line(string text) =>
            new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = text };

        private static CommandSetVariable Set(string assignments)
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(assignments, out List<VariableAssignment> parsed, out string error),
                Is.True, error);
            return new CommandSetVariable { Assignments = parsed };
        }
    }

    [Serializable]
    public class RecordingEffectCommand : CommandBase
    {
        public static readonly List<string> AppliedKeys = new List<string>();
        public static readonly List<string> AppliedEffects = new List<string>();

        public string RecordedKey;
        public string RecordedData = "apply";
        public string RecordedBaseline;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (RecordedKey != null) scenarioRunner.RecordSceneEffect(this, RecordedKey, RecordedData, RecordedBaseline);
            return UniTask.CompletedTask;
        }

        public override string FindSavedSceneEffectProblem(ScenarioRunner scenarioRunner, string key, string data,
            Object recordedTarget)
        {
            return data == "needs-saved-flag" && !scenarioRunner.Blackboard.GetBool("SavedFlag") ? "SavedFlag is not set." : null;
        }

        public override UniTask ApplySavedSceneEffectAsync(ScenarioRunner scenarioRunner, string key, string data,
            CancellationToken ct)
        {
            if (data == "stop-before-apply")
            {
                scenarioRunner.StopScenario();
                ct.ThrowIfCancellationRequested();
            }

            if (data == "apply-then-fail")
            {
                AppliedKeys.Add(key);
                scenarioRunner.ReportSceneEffectApplied(this, key, null);
                MarkFailed("the follow-up work after the change failed.");
                return UniTask.CompletedTask;
            }

            if (data == "apply-then-stop")
            {
                AppliedKeys.Add(key);
                scenarioRunner.ReportSceneEffectApplied(this, key, null);
                scenarioRunner.StopScenario();
                ct.ThrowIfCancellationRequested();
            }

            AppliedKeys.Add(key);
            AppliedEffects.Add(GetType().Name + ":" + data);
            if (data == "fail") MarkFailed("the recorded effect failed.");
            if (data == "stop") scenarioRunner.StopScenario();
            return UniTask.CompletedTask;
        }
    }

    public sealed class ThrowingCommandPreparer : ICommandPreparer
    {
        public bool Throws;

        public void PrepareCommand(CommandBase command)
        {
            if (Throws && command is RecordingEffectCommand) throw new InvalidOperationException("The test preparer is told to throw.");
        }
    }

    [Serializable]
    public sealed class SecondRecordingEffectCommand : RecordingEffectCommand
    {
    }

    [Serializable]
    public sealed class SetGameObjectAgainCommand : CommandSetGameObject
    {
    }

    [Serializable]
    public sealed class NestThenMarkCommand : CommandBase
    {
        public string ChildId;
        public string ResumeChildId;

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            await NestThenMarkAsync(scenarioRunner, ChildId, ct);
        }

        public override async UniTask ResumeSavedNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct)
        {
            if (scenarioId != ChildId)
            {
                SkipSavedNestedScenario(scenarioRunner, scenarioId);
                return;
            }

            await NestThenMarkAsync(scenarioRunner, ResumeChildId ?? ChildId, ct);
        }

        private static async UniTask NestThenMarkAsync(ScenarioRunner scenarioRunner, string childId, CancellationToken ct)
        {
            await scenarioRunner.ExecuteNestedScenarioAsync(scenarioRunner.Database.GetScenario(childId), ct);
            scenarioRunner.Blackboard.SetBool("ChildReturned", true);
        }
    }
}
