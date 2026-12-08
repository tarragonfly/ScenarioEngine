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
    public sealed class StageCommandTests
    {
        private static readonly string[] SlotNames = { "Left", "Center", "Right" };
        private readonly List<Object> _created = new List<Object>();
        private ScenarioRunner _runner;
        private ScenarioDatabase _database;
        private CharacterStage _stage;
        private RecordingCharacterLook _lookPrefab;

        [SetUp]
        public void SetUp()
        {
            GameObject runnerObject = Track(new GameObject("Scenario Runner"));
            _runner = runnerObject.AddComponent<ScenarioRunner>();
            _runner.SetCommandPreparer(new EmptyCommandPreparer());
            _database = Track(ScriptableObject.CreateInstance<ScenarioDatabase>());
            _runner.Database = _database;

            GameObject lookPrefab = Track(new GameObject("Mia Look"));
            _lookPrefab = lookPrefab.AddComponent<RecordingCharacterLook>();
            _database.Characters = Track(TestCharacterCasts.With(
                new CharacterRecord("NAR", "Narrator"),
                new CharacterRecord("MIA", "Mia").WithLookPrefab(lookPrefab),
                new CharacterRecord("BEN", "Ben").WithLookPrefab(lookPrefab)));
        }

        [TearDown]
        public void TearDown()
        {
            for (int index = _created.Count - 1; index >= 0; index--)
            {
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            }

            _created.Clear();
        }

        [Test]
        public async Task ShowCharacter_SpawnsMovesPosesAndHides()
        {
            AttachStage();

            await PlayAsync("FixEnter", Show("MIA", "Happy", "Left"));
            RecordingCharacterLook look = ShownLook("MIA");
            Assert.That(look.transform.position, Is.EqualTo(Anchor("Left").position));
            Assert.That(look.AppliedPoses, Is.EqualTo(new[] { "Happy" }));
            Assert.That(look.Opacity, Is.EqualTo(1f));

            await PlayAsync("FixMove", Show("MIA", "Happy", "Left"), Show("MIA", null, "Right"), Show("MIA", "Idle", null));
            look = ShownLook("MIA");
            Assert.That(look.transform.position, Is.EqualTo(Anchor("Right").position));
            Assert.That(look.AppliedPoses, Is.EqualTo(new[] { "Happy", "Idle" }));

            await PlayAsync("FixHide", Show("MIA", null, null), new CommandHideCharacter { CharacterId = "MIA", Seconds = 0f });
            Assert.That(_stage.transform.Find("MIA"), Is.Null);
            Assert.That(_runner.Stage.Characters, Is.Empty);
        }

        [Test]
        public async Task ShowCharacter_FadesInOverItsSeconds()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue,
                new CommandShowCharacter { CharacterId = "MIA", Slot = "Left", Seconds = 1f });

            RecordingCharacterLook look = ShownLook("MIA");
            Assert.That(look.Opacity, Is.Zero);
            _stage.AdvanceTransitions(0.5f);
            Assert.That(look.Opacity, Is.EqualTo(0.75f).Within(0.0001f));
            _stage.AdvanceTransitions(0.5f);
            Assert.That(look.Opacity, Is.EqualTo(1f));

            dialogue.TrySetResult();
            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task ShowCharacter_MovesToAnotherSlotOverItsSeconds()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue, Show("MIA", null, "Left"),
                new CommandShowCharacter { CharacterId = "MIA", Slot = "Right", Seconds = 1f });

            Transform character = ShownLook("MIA").transform;
            Vector3 halfway = Vector3.Lerp(Anchor("Left").position, Anchor("Right").position, 0.5f);
            _stage.AdvanceTransitions(0.5f);
            Assert.That(Vector3.Distance(character.position, halfway), Is.LessThan(0.0001f));
            _stage.AdvanceTransitions(0.5f);
            Assert.That(Vector3.Distance(character.position, Anchor("Right").position), Is.LessThan(0.0001f));

            dialogue.TrySetResult();
            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task HideCharacter_FadesOutThenRemovesTheCharacter()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue, Show("MIA", null, "Left"),
                new CommandHideCharacter { CharacterId = "MIA", Seconds = 1f });

            RecordingCharacterLook look = ShownLook("MIA");
            _stage.AdvanceTransitions(0.5f);
            Assert.That(look.Opacity, Is.EqualTo(0.25f).Within(0.0001f));
            _stage.AdvanceTransitions(0.5f);
            Assert.That(_stage.transform.Find("MIA"), Is.Null);

            dialogue.TrySetResult();
            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task ShowCharacter_EndsAFadeWhoseLookThrowsAndTheNextRunPlays()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue,
                new CommandShowCharacter { CharacterId = "MIA", Slot = "Left", Seconds = 1f });
            ShownLook("MIA").ThrowsOnSetOpacity = true;
            LogAssert.Expect(LogType.Error, new Regex(@"\[StageTween\].*told to throw"));

            _stage.AdvanceTransitions(0.5f);
            dialogue.TrySetResult();

            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            ScenarioRunResult next = await PlayAsync("FixNext", new CommandLog { Message = "Fix" });
            Assert.That(next.Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task ShowCharacter_WaitsForItsFadeOutsidePlayMode()
        {
            AttachStage();
            bool tailRan = false;

            ScenarioRunResult result = await PlayAsync("FixWaitedFade",
                new CommandShowCharacter { CharacterId = "MIA", Slot = "Left", Seconds = 0.05f, Wait = true },
                new CallbackCommand(() => tailRan = true));

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(tailRan, Is.True);
            Assert.That(ShownLook("MIA").Opacity, Is.EqualTo(1f));
        }

        [Test]
        public async Task ShowCharacter_StartedFromALookCallbackDuringAFade_StillFinishesItsWaitedFade()
        {
            AttachStage();
            await PlayAsync("FixFirst", new CommandShowCharacter { CharacterId = "MIA", Slot = "Left", Seconds = 5f });
            SoScenario next = NewScenario("FixSecond",
                new CommandShowCharacter { CharacterId = "BEN", Slot = "Right", Seconds = 0.05f, Wait = true });
            bool started = false;
            Task<ScenarioRunResult> second = null;
            ShownLook("MIA").OnOpacitySet = () =>
            {
                if (started) return;
                started = true;
                second = _runner.PlayScenarioAsync(next).AsTask();
            };

            _stage.AdvanceTransitions(0.1f);

            Assert.That(started, Is.True);
            Assert.That((await second).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(ShownLook("BEN").Opacity, Is.EqualTo(1f));
        }

        [Test]
        public async Task Restore_RejectsASaveWhoseCharacterHasNoSlotOnTheStageAndKeepsTheActiveRun()
        {
            AttachStage();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixCheckpoint", Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Object.DestroyImmediate(Anchor("Left").gameObject);

            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);
                Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(restored.Message, Does.Contain("MIA").And.Contain("Left"));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.That(_runner.IsRunning, Is.True);
            Assert.That((await _runner.CaptureStateAsync()).Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            advance.TrySetResult();
            Assert.That((await active).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task Restore_FailsWhenACharacterCanNoLongerBeShownAfterTheActiveRunEnded()
        {
            AttachStage();
            _runner.Blackboard.SetInt("FixGold", 1);
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixCheckpoint", Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            _runner.Blackboard.SetInt("FixGold", 2);
            _runner.OnScenarioRunEnd += () => Object.DestroyImmediate(Anchor("Left").gameObject);

            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);
                Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(restored.Message, Does.Contain("MIA"));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            await active;
            Assert.That(_runner.IsRunning, Is.False);
            Assert.That(_runner.Stage.Characters, Is.Empty);
            Assert.That(_stage.transform.Find("MIA"), Is.Null);
            Assert.That(_runner.Blackboard.GetInt("FixGold"), Is.EqualTo(2));
        }

        [Test]
        public async Task Restore_IsReplacedWhenALookStopsPlaybackWhileItIsTried()
        {
            AttachStage();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixCheckpoint", Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));

            _lookPrefab.RunnerToStopOnSetOpacity = _runner;
            ScenarioRunResult restored;
            try
            {
                restored = await _runner.RestoreStateAsync(capture.State);
            }
            finally
            {
                _lookPrefab.RunnerToStopOnSetOpacity = null;
            }

            await active;
            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Replaced));
            Assert.That(_runner.IsRunning, Is.False);
        }

        [Test]
        public async Task Restore_FailsWhenTheStageDetachesAfterTheActiveRunEnded()
        {
            AttachStage();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixCheckpoint", Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            _runner.OnScenarioRunEnd += () => _runner.DetachStage(_stage);

            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);
                Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(restored.Message, Does.Contain("detached"));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            await active;
            Assert.That(_runner.IsRunning, Is.False);
            Assert.That(_runner.Stage.Characters, Is.Empty);
        }

        [Test]
        public async Task Restore_KeepsTheSavedStageOnARunnerWithNoCharacterStage()
        {
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixStateOnly", Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source,
                new ScenarioRunOptions { AllowMissingCharacterStage = true }, default).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            await _runner.StopScenarioAsync();
            await active;
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;

            ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.Stage.Find("MIA").Slot, Is.EqualTo("Left"));
        }

        [Test]
        public async Task Restore_RejectsUnreadableStageDataAndKeepsTheActiveRun()
        {
            AttachStage();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixCheckpoint", Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            capture.State.StageJson = "{ not json";

            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);
                Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.That(_runner.IsRunning, Is.True);
            Assert.That(_runner.Stage.Find("MIA"), Is.Not.Null);
            Assert.That((await _runner.CaptureStateAsync()).Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            advance.TrySetResult();
            Assert.That((await active).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task HideCharacter_RemovesTheCharacterWhenItsLookThrowsCancellationOnTheLastStep()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue, Show("MIA", null, "Left"),
                new CommandHideCharacter { CharacterId = "MIA", Seconds = 1f });
            _stage.AdvanceTransitions(0.5f);
            ShownLook("MIA").ThrowsCancellationOnSetOpacity = true;
            LogAssert.Expect(LogType.Error, new Regex(@"\[StageTween\].*told to cancel"));

            _stage.AdvanceTransitions(0.5f);

            Assert.That(_stage.transform.Find("MIA"), Is.Null);
            dialogue.TrySetResult();
            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task Restore_RejectsASaveWhoseLookThrowsAndKeepsTheActiveRun()
        {
            AttachStage();
            _runner.Blackboard.SetInt("FixGold", 1);
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixCheckpoint", Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));

            _runner.Blackboard.SetInt("FixGold", 2);
            _lookPrefab.ThrowsOnSetOpacity = true;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);
                Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(restored.Message, Does.Contain("MIA").And.Contain("told to throw"));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                _lookPrefab.ThrowsOnSetOpacity = false;
            }

            Assert.That(_runner.IsRunning, Is.True);
            Assert.That(_runner.Blackboard.GetInt("FixGold"), Is.EqualTo(2));
            Assert.That(_stage.transform.Find("MIA"), Is.Not.Null);
            Assert.That(_stage.transform.childCount, Is.EqualTo(SlotNames.Length + 1));
            Assert.That((await _runner.CaptureStateAsync()).Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            advance.TrySetResult();
            Assert.That((await active).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task ShowCharacter_FinishesItsFadeWhenTheRunFastForwards()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue,
                new CommandShowCharacter { CharacterId = "MIA", Slot = "Left", Seconds = 60f, Wait = true });
            RecordingCharacterLook look = ShownLook("MIA");
            Assert.That(look.Opacity, Is.Zero);

            _runner.TriggerFastForward();
            dialogue.TrySetResult();

            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(look.Opacity, Is.EqualTo(1f));
        }

        [Test]
        public async Task ShowCharacter_FinishesARunningFadeBeforeTheNextTransition()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue,
                new CommandShowCharacter { CharacterId = "MIA", Slot = "Left", Seconds = 1f }, Show("MIA", "Happy", null));

            Assert.That(ShownLook("MIA").Opacity, Is.EqualTo(1f));

            dialogue.TrySetResult();
            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task FinishTransitions_RemovesACharacterThatIsFadingOut()
        {
            AttachStage();
            Task<ScenarioRunResult> run = PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue, Show("MIA", null, "Left"),
                new CommandHideCharacter { CharacterId = "MIA", Seconds = 1f });
            _stage.AdvanceTransitions(0.25f);
            Assert.That(_stage.transform.Find("MIA"), Is.Not.Null);

            _stage.FinishTransitions();

            Assert.That(_stage.transform.Find("MIA"), Is.Null);
            dialogue.TrySetResult();
            Assert.That((await run).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NaN)]
        [TestCase(-0.5f)]
        public async Task StageCommands_FailForATimeThatIsNotZeroOrMoreSeconds(float seconds)
        {
            AttachStage();
            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult shown = await PlayAsync("FixBadShowTime",
                    new CommandShowCharacter { CharacterId = "MIA", Slot = "Left", Seconds = seconds });
                Assert.That(shown.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(_runner.Stage.Characters, Is.Empty);

                ScenarioRunResult hidden = await PlayAsync("FixBadHideTime", Show("MIA", null, "Left"),
                    new CommandHideCharacter { CharacterId = "MIA", Seconds = seconds });
                Assert.That(hidden.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(_runner.Stage.Find("MIA"), Is.Not.Null);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public async Task ShowCharacter_FailsWhenTheDefaultTransitionTimeIsNotZeroOrMoreSeconds()
        {
            AttachStage();
            _database.Characters.SetDefaults(new CharacterDefaults(SpeakerStyle.Plain, Color.red, "Center", float.PositiveInfinity));
            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult result = await PlayAsync("FixBadDefaultTime",
                    new CommandShowCharacter { CharacterId = "MIA", Slot = "Left" });
                Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(_runner.Stage.Characters, Is.Empty);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public async Task ShowCharacter_UsesTheDefaultSlotForACharacterNotOnStage()
        {
            AttachStage();

            await PlayAsync("FixDefaultSlot", Show("MIA", null, null));

            Assert.That(_runner.Stage.Find("MIA").Slot, Is.EqualTo("Center"));
            Assert.That(ShownLook("MIA").transform.position, Is.EqualTo(Anchor("Center").position));
        }

        [Test]
        public async Task Restore_TakesTheStageFromTheSaveEvenAfterAGoTo()
        {
            AttachStage();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            NewScenario("FixAfterGoTo", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            SoScenario source = NewScenario("FixBeforeGoTo", Show("MIA", "Happy", "Left"),
                new CommandGoToScenario { TargetScenarioId = "FixAfterGoTo" });

            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            await _runner.StopScenarioAsync();
            await active;

            await PlayAsync("FixEmptyStage", new CommandLog { Message = "Fix" });
            Assert.That(_stage.transform.Find("MIA"), Is.Null);

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();
            Assert.That(_runner.Stage.Find("MIA").Pose, Is.EqualTo("Happy"));
            RecordingCharacterLook look = ShownLook("MIA");
            Assert.That(look.transform.position, Is.EqualTo(Anchor("Left").position));
            Assert.That(look.AppliedPoses, Is.EqualTo(new[] { "Happy" }));
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task Restore_AppliesASceneEffectOnAnObjectInsideASavedStageCharacter()
        {
            AttachStage();
            new GameObject("Hat").transform.SetParent(_lookPrefab.transform);
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixHat", Show("MIA", "Happy", "Left"),
                new CallbackCommand((runner, ct) => new CommandSetGameObject
                {
                    Target = ShownLook("MIA").transform.Find("Hat").gameObject,
                    IsActive = false,
                }.ExecuteAsync(runner, ct)),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await active;
            await PlayAsync("FixEmptyStage", new CommandLog { Message = "Fix" });

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();

            Assert.That(ShownLook("MIA").transform.Find("Hat").gameObject.activeSelf, Is.False);
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task StartOver_ShowsTheSavedStageBeforeApplyingAnEffectInsideACharacter()
        {
            AttachStage();
            new GameObject("Hat").transform.SetParent(_lookPrefab.transform);
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixGoneHat", Show("MIA", "Happy", "Left"),
                new CallbackCommand((runner, ct) => new CommandSetGameObject
                {
                    Target = ShownLook("MIA").transform.Find("Hat").gameObject,
                    IsActive = false,
                }.ExecuteAsync(runner, ct)),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await active;
            await PlayAsync("FixEmptyStage", new CommandLog { Message = "Fix" });
            _database.SoScenarios.Remove("FixGoneHat");

            ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.StartOver), restored.Message);
            Assert.That(ShownLook("MIA").transform.Find("Hat").gameObject.activeSelf, Is.False);
        }

        [Test]
        public async Task SceneEffectOnAHiddenCharacter_IsNotCarriedToItsNextLook()
        {
            AttachStage();
            new GameObject("Hat").transform.SetParent(_lookPrefab.transform);
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            SoScenario source = NewScenario("FixRespawn", Show("MIA", "Happy", "Left"),
                new CallbackCommand((runner, ct) => new CommandSetGameObject
                {
                    Target = ShownLook("MIA").transform.Find("Hat").gameObject,
                    IsActive = false,
                }.ExecuteAsync(runner, ct)),
                new CommandHideCharacter { CharacterId = "MIA", Seconds = 0f },
                Show("MIA", "Happy", "Left"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();

            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            await _runner.StopScenarioAsync();
            await active;

            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            Assert.That(capture.State.SceneEffects, Is.Empty);
        }

        [Test]
        public async Task Play_StartsWithAnEmptyStage()
        {
            AttachStage();
            await PlayAsync("FixEnter", Show("MIA", "Happy", "Left"));

            await PlayAsync("FixNext", new CommandLog { Message = "Fix" });

            Assert.That(_runner.Stage.Characters, Is.Empty);
            Assert.That(_stage.transform.Find("MIA"), Is.Null);
        }

        [Test]
        public async Task ShowCharacter_WithoutAStage_FailsUnlessTheRunAllowsIt()
        {
            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult failed = await PlayAsync("FixNoStage", Show("MIA", "Happy", "Left"));
                Assert.That(failed.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(_runner.Stage.Characters, Is.Empty);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            SoScenario scenario = NewScenario("FixStateOnly", Show("MIA", "Happy", "Left"));
            ScenarioRunResult allowed = await _runner.PlayScenarioAsync(scenario,
                new ScenarioRunOptions { AllowMissingCharacterStage = true }, default);
            Assert.That(allowed.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.Stage.Find("MIA").Slot, Is.EqualTo("Left"));
        }

        [TestCase("XYZ", null, null)]
        [TestCase("NAR", null, null)]
        [TestCase("MIA", "Sad", null)]
        [TestCase("MIA", null, "Balcony")]
        public async Task ShowCharacter_FailsForAnUnknownCharacterLookPoseOrSlot(string characterId, string pose, string slot)
        {
            AttachStage();
            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult result = await PlayAsync("FixBadShow", Show(characterId, pose, slot));
                Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
                Assert.That(_runner.Stage.Characters, Is.Empty);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [TestCase("Happy", ScenarioRunStatus.Completed)]
        [TestCase("Wave", ScenarioRunStatus.Failed)]
        [TestCase("Sad", ScenarioRunStatus.Failed)]
        public async Task ShowCharacter_WithPoseIds_NeedsAnIdTheLookHasAnEntryFor(string pose, ScenarioRunStatus expected)
        {
            _database.Characters = Track(TestCharacterCasts.With(
                new CharacterRecord("MIA", "Mia").WithLookPrefab(_lookPrefab.gameObject).WithPoseIds("Idle", "Happy", "Wave")));
            AttachStage();
            LogAssert.ignoreFailingMessages = true;
            try
            {
                ScenarioRunResult result = await PlayAsync("PoseIds", Show("MIA", pose, "Left"));

                Assert.That(result.Status, Is.EqualTo(expected));
                if (expected == ScenarioRunStatus.Completed) Assert.That(ShownLook("MIA").AppliedPoses, Is.EqualTo(new[] { pose }));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }
        }

        [Test]
        public void TextCommands_ParseIntoStageCommands()
        {
            bool parsed = ScenarioTextParser.TryParse("@char MIA pose:Happy at:Left time:0.5 wait:true\n@hidechar MIA time:0",
                "test", out List<CommandBase> commands, out List<string> errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            CommandShowCharacter show = (CommandShowCharacter)commands[0];
            Assert.That(show.CharacterId, Is.EqualTo("MIA"));
            Assert.That(show.Pose, Is.EqualTo("Happy"));
            Assert.That(show.Slot, Is.EqualTo("Left"));
            Assert.That(show.Seconds, Is.EqualTo(0.5f));
            Assert.That(show.Wait, Is.True);
            CommandHideCharacter hide = (CommandHideCharacter)commands[1];
            Assert.That(hide.CharacterId, Is.EqualTo("MIA"));
            Assert.That(hide.Seconds, Is.Zero);
        }

        private void AttachStage()
        {
            GameObject stageObject = Track(new GameObject("Character Stage"));
            _stage = stageObject.AddComponent<CharacterStage>();
            using (SerializedObject serialized = new SerializedObject(_stage))
            {
                serialized.FindProperty("_runner").objectReferenceValue = _runner;
                SerializedProperty slots = serialized.FindProperty("_slots");
                slots.arraySize = SlotNames.Length;
                for (int index = 0; index < SlotNames.Length; index++)
                {
                    Transform anchor = new GameObject(SlotNames[index]).transform;
                    anchor.SetParent(stageObject.transform, false);
                    anchor.localPosition = new Vector3(index * 5f - 5f, -4f, 0f);
                    SerializedProperty slot = slots.GetArrayElementAtIndex(index);
                    slot.FindPropertyRelative("_name").stringValue = SlotNames[index];
                    slot.FindPropertyRelative("_anchor").objectReferenceValue = anchor;
                }

                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            _runner.AttachStage(_stage);
        }

        private Transform Anchor(string slot)
        {
            Assert.That(_stage.TryGetAnchor(slot, out Transform anchor), Is.True);
            return anchor;
        }

        private RecordingCharacterLook ShownLook(string characterId)
        {
            Transform shown = _stage.transform.Find(characterId);
            Assert.That(shown, Is.Not.Null, $"'{characterId}' is not on the stage.");
            return shown.GetComponent<RecordingCharacterLook>();
        }

        private async Task<ScenarioRunResult> PlayAsync(string id, params CommandBase[] commands) =>
            await _runner.PlayScenarioAsync(NewScenario(id, commands));

        private Task<ScenarioRunResult> PlayUntilDialogueAsync(out UniTaskCompletionSource dialogue, params CommandBase[] commands)
        {
            UniTaskCompletionSource shownLine = new UniTaskCompletionSource();
            dialogue = shownLine;
            _runner.OnDialogueRequested = (_, _, _, ct) => shownLine.Task.AttachExternalCancellation(ct);
            List<CommandBase> withDialogue = new List<CommandBase>(commands)
            {
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Fix" },
            };
            return _runner.PlayScenarioAsync(NewScenario("FixAnimated", withDialogue.ToArray())).AsTask();
        }

        private SoScenario NewScenario(string id, params CommandBase[] commands)
        {
            SoScenario scenario = Track(ScriptableObject.CreateInstance<SoScenario>());
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            _database.SoScenarios[id] = scenario;
            return scenario;
        }

        private static CommandShowCharacter Show(string characterId, string pose, string slot) =>
            new CommandShowCharacter { CharacterId = characterId, Pose = pose, Slot = slot, Seconds = 0f };

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}