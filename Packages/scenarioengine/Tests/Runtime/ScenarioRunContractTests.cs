using System;
using System.Collections.Generic;
using System.Linq;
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
    public sealed class ScenarioRunContractTests
    {
        private readonly List<Object> _created = new List<Object>();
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
            _runner.Database = _database;
        }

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

        [TestCase("null")]
        [TestCase("dialogue")]
        [TestCase("choice")]
        public async Task InvalidCommand_FailsOnceAndNeverExecutesTheTail(string kind)
        {
            if (kind == "dialogue")
            {
                AddNarrator();
            }

            CommandBase command = null;
            if (kind == "dialogue") command = new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Fix" };
            else if (kind == "choice") command = Choice("FixTarget");
            bool tailRan = false;
            SoScenario source = NewScenarioInDatabase("FixSource", command, new CallbackCommand((_, _) =>
            {
                tailRan = true;
                return UniTask.CompletedTask;
            }));
            int completions = 0;
            int ends = 0;
            _runner.OnRunCompleted += _ => completions++;
            _runner.OnScenarioRunEnd += () => ends++;
            if (command != null)
                LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[Command(TextDialogue|Choice)\].*UI is unavailable"));
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ScenarioRunner\].*(null command|UI is unavailable)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(source);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(result.CommandIndex, Is.Zero);
            Assert.That(tailRan, Is.False);
            Assert.That(completions, Is.EqualTo(1));
            Assert.That(ends, Is.EqualTo(1));
            Assert.That(_runner.IsRunning, Is.False);
        }

        [Test]
        public async Task SubscriberExceptions_DoNotSuppressOtherSubscribersOrCompletion()
        {
            int commands = 0;
            int ends = 0;
            int completions = 0;
            _runner.OnBeforeCommandExecute += (_, _, _) => throw new InvalidOperationException("Fix observer");
            _runner.OnBeforeCommandExecute += (_, _, _) => commands++;
            _runner.OnScenarioRunEnd += () => throw new InvalidOperationException("Fix observer");
            _runner.OnScenarioRunEnd += () => ends++;
            _runner.OnRunCompleted += _ => throw new InvalidOperationException("Fix observer");
            _runner.OnRunCompleted += _ => completions++;
            for (int index = 0; index < 3; index++)
                LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ScenarioRunner\].*subscriber threw"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(NewScenarioInDatabase("FixObservers",
                Set("FixFlag=true")));

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.Blackboard.GetBool("FixFlag"), Is.True);
            Assert.That(new[] { commands, ends, completions }, Is.EqualTo(new[] { 1, 1, 1 }));
            Assert.That(_runner.IsRunning, Is.False);
        }

        [Test]
        public async Task ConcurrentPlayRestoreStop_SupersedesQueuedRequestsWithoutDuplicateCompletion()
        {
            AddNarrator();
            UniTaskCompletionSource cleanup = new UniTaskCompletionSource();
            UniTaskCompletionSource waiting = new UniTaskCompletionSource();
            SoScenario slow = NewScenarioInDatabase("FixSlow", new CallbackCommand((_, ct) => waiting.Task.AttachExternalCancellation(ct),
                () => cleanup.Task));
            SoScenario target = NewScenarioInDatabase("FixTarget", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Fix" });
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            List<ScenarioRunResult> results = new List<ScenarioRunResult>();
            _runner.OnRunCompleted += results.Add;
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(slow).AsTask();
            Task<ScenarioRunResult> play = _runner.PlayScenarioAsync(target).AsTask();
            Task<ScenarioRunResult> restore = _runner.RestoreStateAsync(State(target)).AsTask();
            Task stop = _runner.StopScenarioAsync().AsTask();
            Assert.That(stop.IsCompleted, Is.False, "Cancellation cleanup must retain ownership until it finishes.");
            cleanup.TrySetResult();
            await stop;
            ScenarioRunResult[] completed = await Task.WhenAll(active, play, restore);
            _runner.OnRunCompleted -= results.Add;
            Assert.That(completed.Select(item => item.Status), Is.EqualTo(new[]
                { ScenarioRunStatus.Cancelled, ScenarioRunStatus.Replaced, ScenarioRunStatus.Replaced }));
            Assert.That(results.Count, Is.EqualTo(3));
            Assert.That(results.Select(item => item.RunId).Distinct().Count(), Is.EqualTo(3));
            Assert.That(_runner.IsRunning, Is.False);
            Assert.That((await _runner.PlayScenarioAsync(target)).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [TestCase("older engine")]
        [TestCase("no engine version")]
        [TestCase("game version")]
        [TestCase("database")]
        [TestCase("counts")]
        [TestCase("renames")]
        [TestCase("rename history")]
        [TestCase("negative renames")]
        [TestCase("missing position")]
        [TestCase("empty rename digest")]
        [TestCase("json")]
        public async Task MalformedRestore_LeavesHealthyRunAndBlackboardUntouched(string corruption)
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            SoScenario source = NewScenarioInDatabase("FixSave", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Fix" });
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            _runner.Blackboard.SetInt("FixValue", 7);
            string runId = _runner.RunId;
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            SequencerState state = capture.State;
            switch (corruption)
            {
                case "older engine": state.EngineVersion = "0.1.0"; break;
                case "no engine version": state.EngineVersion = null; break;
                case "game version": state.GameVersion = "1.x"; break;
                case "database": state.DatabaseIdentity = "FixOther"; break;
                case "counts": state.InvocationCounts.Add(new ScenarioInvocationCount { ScenarioId = "FixSave", Count = -1 }); break;
                case "renames": state.RenamesSeenAtSave = 2; break;
                case "negative renames": state.RenamesSeenAtSave = -1; break;
                case "missing position": state.CallStack[0].CommandFingerprint = null; break;
                case "empty rename digest": state.RenameLogDigest = null; break;
                case "rename history":
                    _database.RecordRename("Unrelated", "Elsewhere");
                    state.RenamesSeenAtSave = 1;
                    state.RenameLogDigest = "FixOther";
                    break;
                case "json": state.BlackboardJson = "[{\"Key\":\"FixValue\",\"Type\":\"int\",\"Value\":99},null]"; break;
            }
            ScenarioRunResult rejected = await _runner.RestoreStateAsync(state);
            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(rejected.Message, Is.Not.Empty);
            Assert.That(_runner.IsRunning, Is.True);
            Assert.That(_runner.RunId, Is.EqualTo(runId));
            Assert.That(_runner.Blackboard.GetInt("FixValue"), Is.EqualTo(7));
            Assert.That(_runner.LastFailure, Is.Null);
            advance.TrySetResult();
            Assert.That((await active).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task SaveObjectFromAnotherEngineRelease_IsRejectedForItsVersionBeforeItsRenameHistory()
        {
            SoScenario target = NewScenarioInDatabase("FixTarget", new CommandLog { Message = "Fix" });
            SequencerState state = State(target);
            state.EngineVersion = "0.1.0";
            state.RenameLogDigest = null;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("written by Scenario Engine 0.1.0"));

            ScenarioRunResult rejected = await _runner.RestoreStateAsync(state);

            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(rejected.Message, Does.Contain("TryReadJson"));
        }

        [Test]
        public async Task UnansweredChoice_ShowsChoicesAndWaitsBeforeNormalTargetExecution()
        {
            int earlierCommandRuns = 0;
            int targets = 0;
            _database.InferredVariables.Add(new InferredVariable { Key = "FixValue", Type = VariableType.Int });
            NewScenarioInDatabase("FixTarget", new CallbackCommand((runner, _) =>
            {
                Assert.That(runner.IsRestoring, Is.False);
                targets++;
                return UniTask.CompletedTask;
            }));
            SoScenario source = NewScenarioInDatabase("FixChoice",
                Set("FixValue=1"),
                new CallbackCommand(() => earlierCommandRuns++),
                Choice("FixTarget"));
            UniTaskCompletionSource<int> answer = new UniTaskCompletionSource<int>();
            int choiceRequestCount = 0;
            _runner.OnChoiceRequested = (choices, ct) =>
            {
                Assert.That(choices[0].ChoiceId, Is.EqualTo("FixChoice"));
                choiceRequestCount++;
                return answer.Task.AttachExternalCancellation(ct);
            };
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            _runner.Blackboard.SetInt("FixValue", 9);
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            await _runner.StopScenarioAsync();
            Assert.That((await active).Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            answer = new UniTaskCompletionSource<int>();
            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();
            Assert.That(restored.IsCompleted, Is.False);
            Assert.That(choiceRequestCount, Is.EqualTo(2));
            Assert.That(targets, Is.Zero);
            Assert.That(_runner.Blackboard.GetInt("FixValue"), Is.EqualTo(9));
            Assert.That(earlierCommandRuns, Is.EqualTo(1));
            answer.TrySetResult(0);
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(targets, Is.EqualTo(1));
            Assert.That(_runner.DecisionHistory, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task Restore_LoadsAfterTheExitedChoiceScenarioChanged()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            NewScenarioInDatabase("DecisionEnd", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            CommandChoice choice = Choice("DecisionEnd");
            SoScenario source = NewScenarioInDatabase("DecisionStart", choice);
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Assert.That(capture.State.CallStack.Any(frame => frame.ScenarioId == "DecisionStart"), Is.False);
            await _runner.StopScenarioAsync();
            await active;

            choice.Choices[0].Label = "A different decision with the same permanent ID";
            source.Commands.Insert(0, new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "A new opening line" });
            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();

            Assert.That(restored.IsCompleted, Is.False);
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.DecisionHistory[0].TargetScenarioId, Is.EqualTo("DecisionEnd"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task Restore_FollowsAScenarioRenamedByTheRenameTool(bool isTextScenario)
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            IScenario source = isTextScenario
                ? NewTextScenarioInDatabase("OldName", "NAR: Checkpoint\n")
                : NewScenarioInDatabase("OldName", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            await _runner.StopScenarioAsync();
            await active;

            RenameInDatabase("OldName", "NewName");
            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();

            Assert.That(restored.IsCompleted, Is.False);
            ScenarioStateCaptureResult restoredCapture = await _runner.CaptureStateAsync();
            Assert.That(restoredCapture.State.CallStack[0].ScenarioId, Is.EqualTo("NewName"));
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task Restore_DropsTheCountOfADeletedScenarioWhoseIdARenameTook()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            NewScenarioInDatabase("Second", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            SoScenario first = NewScenarioInDatabase("First", new CommandGoToScenario { TargetScenarioId = "Second" });
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(first).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.State.InvocationCounts.Select(count => count.ScenarioId), Is.EquivalentTo(new[] { "First", "Second" }));
            await _runner.StopScenarioAsync();
            await active;

            _database.SoScenarios.Remove("First");
            RenameInDatabase("Second", "First");
            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();

            Assert.That(restored.IsCompleted, Is.False, _runner.LastFailure?.Message);
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task DatabaseWithoutIdentity_RefusesToCaptureAndToRestore()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            SoScenario source = NewScenarioInDatabase("FixSave", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult saved = await _runner.CaptureStateAsync();
            SetSerializedField(_database, "_databaseIdentity", "ScenarioDatabase");

            ScenarioStateCaptureResult refused = await _runner.CaptureStateAsync();
            advance.TrySetResult();
            await active;
            saved.State.DatabaseIdentity = "ScenarioDatabase";
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("has no identity yet"));
            ScenarioRunResult rejected = await _runner.RestoreStateAsync(saved.State);

            Assert.That(refused.Status, Is.EqualTo(ScenarioCaptureStatus.NotSaveableNow));
            Assert.That(refused.Message, Does.Contain("no identity"));
            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
        }

        [Test]
        public void FindRenamedId_ReplaysOnlyTheRenamesRecordedAfterTheSaveInOrder()
        {
            _database.RecordRename("First", "Second");
            _database.RecordRename("Second", "Third");
            _database.RecordRename("Back", "Away");
            _database.RecordRename("Away", "Back");

            Assert.That(_database.FindRenamedId("First", 0, out bool firstTaken), Is.EqualTo("Third"));
            Assert.That(firstTaken, Is.False);
            Assert.That(_database.FindRenamedId("Back", 0, out _), Is.EqualTo("Back"));
            Assert.That(_database.FindRenamedId("Away", 0, out bool awayTaken), Is.EqualTo("Away"));
            Assert.That(awayTaken, Is.True, "Away didn't exist before Back was renamed to it, so an older save's Away was another scenario.");
            Assert.That(_database.FindRenamedId("Second", 1, out _), Is.EqualTo("Third"));
            Assert.That(_database.FindRenamedId("First", 2, out _), Is.EqualTo("First"));
            Assert.That(_database.FindRenamedId("Unknown", 0, out bool unknownTaken), Is.EqualTo("Unknown"));
            Assert.That(unknownTaken, Is.False);
            Assert.That(_database.RenamedScenarios.Select(rename => rename.OldId), Is.EqualTo(new[] { "First", "Second", "Back", "Away" }));
        }

        [Test]
        public void RenameCatalogEntry_MovesTheScenarioAndItsAssetGuidToTheNewId()
        {
            SoScenario scenario = NewScenarioInDatabase("OldName");
            _database.SetScenarioAssetGuids(new Dictionary<string, string> { ["OldName"] = "scenario-asset" });

            _database.RenameCatalogEntry("OldName", "NewName");

            Assert.That(_database.ContainsScenario("OldName"), Is.False);
            Assert.That(_database.SoScenarios["NewName"], Is.SameAs(scenario));
            Assert.That(_database.FindScenarioAssetGuid("NewName"), Is.EqualTo("scenario-asset"));
            Assert.That(_database.FindScenarioAssetGuid("OldName"), Is.Null);
        }

        [Test]
        public async Task Restore_IgnoresRenamesRecordedBeforeTheSave()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _database.RecordRename("Intro", "Prologue");
            NewScenarioInDatabase("Prologue", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Prologue line" });
            SoScenario intro = NewScenarioInDatabase("Intro", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "New intro line" });
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(intro).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.State.RenamesSeenAtSave, Is.EqualTo(1));
            await _runner.StopScenarioAsync();
            await active;
            _database.SoScenarios.Remove("Intro");

            ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.StartOver), restored.Message);
        }

        [Test]
        public async Task Restore_LoadsAfterTheDatabaseAssetWasRenamed()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            SoScenario source = NewScenarioInDatabase("FixSave", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            _database.AssignRandomIdentityIfMissing();
            _database.name = "Database";
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            await _runner.StopScenarioAsync();
            await active;

            _database.name = "Renamed Database";
            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();

            Assert.That(capture.State.DatabaseIdentity, Is.Not.Empty.And.Not.EqualTo("Database"));
            Assert.That(restored.IsCompleted, Is.False);
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public void DatabaseIdentity_IsRandomAndReplacesAMissingOrOldDefaultOnce()
        {
            ScenarioDatabase other = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(other);
            SetSerializedField(other, "_databaseIdentity", "ScenarioDatabase");
            SetSerializedField(_database, "_databaseIdentity", string.Empty);

            Assert.That(_database.AssignRandomIdentityIfMissing(), Is.True);
            Assert.That(other.AssignRandomIdentityIfMissing(), Is.True);
            string assigned = other.DatabaseIdentity;
            Assert.That(assigned, Is.Not.EqualTo("ScenarioDatabase").And.Not.EqualTo(other.name));
            Assert.That(assigned, Is.Not.EqualTo(_database.DatabaseIdentity));
            Assert.That(other.AssignRandomIdentityIfMissing(), Is.False);
            Assert.That(other.DatabaseIdentity, Is.EqualTo(assigned));
        }

        [Test]
        public void InspectorReset_KeepsTheDatabaseIdentityAndRenames()
        {
            _database.AssignRandomIdentityIfMissing();
            _database.RecordRename("OldName", "NewName");
            string identity = _database.DatabaseIdentity;

            Unsupported.SmartReset(_database);

            Assert.That(_database.DatabaseIdentity, Is.EqualTo(identity));
            Assert.That(_database.RenamedScenarios.Select(rename => rename.OldId), Is.EqualTo(new[] { "OldName" }));
        }

        [Test]
        public async Task Restore_KeepsARecordedDecisionWhoseChoiceIdChanged()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            NewScenarioInDatabase("UnnamedEnd", new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            CommandChoice choice = Choice("UnnamedEnd");
            choice.Choices[0].ChoiceId = string.Empty;
            SoScenario source = NewScenarioInDatabase("UnnamedStart", choice);
            string madeChoiceId = "not called";
            _runner.OnChoiceMade += (choiceId, _) => madeChoiceId = choiceId;
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Assert.That(madeChoiceId, Is.Null.Or.Empty);
            Assert.That(capture.State.DecisionHistory[0].ChoiceId, Is.Null.Or.Empty);
            Assert.That(capture.State.DecisionHistory[0].SelectedIndex, Is.Zero);
            await _runner.StopScenarioAsync();
            await active;
            capture.State.DecisionHistory[0].ChoiceId = "BuyMap";

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();

            Assert.That(restored.IsCompleted, Is.False);
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.DecisionHistory[0].ChoiceId, Is.EqualTo("BuyMap"));
        }

        [TestCase("missing", false)]
        [TestCase("missing", true)]
        [TestCase("unknown", false)]
        [TestCase("unknown", true)]
        public async Task Dialogue_FailsWhenCharacterCannotBeResolved(string resolutionFailure, bool fastForward)
        {
            if (resolutionFailure != "missing") AddNarrator();

            int dialogueCalls = 0;
            bool tailRan = false;
            _runner.OnDialogueRequested = (_, _, _, _) =>
            {
                dialogueCalls++;
                return UniTask.CompletedTask;
            };
            List<CommandBase> commands = new List<CommandBase>();
            if (fastForward)
            {
                commands.Add(new CallbackCommand((runner, _) =>
                {
                    runner.TriggerFastForward();
                    return UniTask.CompletedTask;
                }));
            }

            CommandTextDialogue dialogue = new CommandTextDialogue
            {
                SpeakerId = resolutionFailure == "unknown" ? "UNKNOWN" : "NAR",
                DialogueLine = "Fix",
            };
            commands.Add(dialogue);
            commands.Add(new CallbackCommand((_, _) =>
            {
                tailRan = true;
                return UniTask.CompletedTask;
            }));
            SoScenario source = NewScenarioInDatabase("FixSpeakerFailure", commands.ToArray());
            int commandIndex = fastForward ? 1 : 0;
            string executionMode = fastForward ? "fast-forward" : "normal";
            string failureMessage = resolutionFailure == "unknown"
                ? "Speaker 'UNKNOWN' is not a character in the characters asset."
                : "The scenario database has no characters asset. Run Tools > Scenario Engine > Validate All Scenarios.";
            LogAssert.Expect(LogType.Error, $"[CommandTextDialogue] CommandTextDialogue: {failureMessage}");
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(
                $@"\[ScenarioRunner\].*Scenario 'FixSpeakerFailure', command \[{commandIndex}\] CommandTextDialogue, {executionMode}: CommandTextDialogue: {System.Text.RegularExpressions.Regex.Escape(failureMessage)}"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(source);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(result.CommandIndex, Is.EqualTo(commandIndex));
            Assert.That(_runner.LastFailure.ExecutionMode, Is.EqualTo(executionMode));
            Assert.That(dialogue.HasError, Is.True);
            Assert.That(dialogueCalls, Is.Zero);
            Assert.That(tailRan, Is.False);
        }

        [Test]
        public async Task HeadlessFastForward_AllowsMissingDialogueUiForRegisteredSpeaker()
        {
            AddNarrator();
            SoScenario source = NewScenarioInDatabase("FixHeadlessDialogue",
                new CallbackCommand((runner, _) =>
                {
                    runner.TriggerFastForward();
                    return UniTask.CompletedTask;
                }),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Fix" });
            ScenarioRunOptions options = new ScenarioRunOptions { AllowHeadlessFallback = true };

            ScenarioRunResult result = await _runner.PlayScenarioAsync(source, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.LastFailure, Is.Null);
        }

        [Test]
        public async Task HeadlessRun_CompletesADialogueLineAtOnceWithNoDialogueUi()
        {
            AddNarrator();
            bool tailRan = false;
            SoScenario source = NewScenarioInDatabase("FixHeadlessLine",
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Fix" },
                new CallbackCommand(() => tailRan = true));
            ScenarioRunOptions options = new ScenarioRunOptions { AllowHeadlessFallback = true };

            ScenarioRunResult result = await _runner.PlayScenarioAsync(source, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.LastFailure, Is.Null);
            Assert.That(tailRan, Is.True);
        }

        [TestCase(false, 3)]
        [TestCase(true, 9)]
        public async Task PreviewSetup_ConstructsStateAndRunsSelectionNormallyOnce(bool replay, int expected)
        {
            NewScenarioInDatabase("FixLeaf", Set("FixValue=9"));
            int selectedCalls = 0;
            int callbacks = 0;
            _runner.OnDialogueRequested = (_, _, _, _) => { callbacks++; return UniTask.CompletedTask; };
            SoScenario root = NewScenarioInDatabase("FixPreview",
                Set("FixValue=7"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Skip this" },
                new CommandDelay { DelaySeconds = 10000 },
                new CommandSetGameObject { TargetName = "No world lookup during setup" },
                new CommandLog { Message = "Fix setup log" },
                new CommandNestScenario { TargetScenarioId = "FixLeaf" },
                new CommandNestScenario { TargetScenarioId = "FixLeaf" },
                new CallbackCommand((runner, _) =>
                {
                    Assert.That(runner.IsPreviewSetup || runner.IsRestoring || runner.IsFastForwarding, Is.False);
                    Assert.That(runner.Blackboard.GetInt("FixValue"), Is.EqualTo(expected));
                    selectedCalls++;
                    return UniTask.CompletedTask;
                }));
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(7);
            options.PreviewStartMode = replay ? ScenarioPreviewStartMode.ReplaySetupToSelection : ScenarioPreviewStartMode.StartCleanAtSelection;
            options.VariableOverrides.Add(new ScenarioVariableOverride { Key = "FixValue", Value = "3", Type = VariableType.Int });

            ScenarioRunResult result = await _runner.PlayScenarioAsync(root, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(selectedCalls, Is.EqualTo(1));
            Assert.That(callbacks, Is.Zero);
            Assert.That(_runner.TraceHistory.Count(item => item.Kind == ScenarioTraceEventKind.ScenarioStarted && item.ScenarioId == "FixLeaf"), Is.EqualTo(replay ? 2 : 0));
            Assert.That(_runner.TraceHistory.Any(item => item.Message == "Setup log: Fix setup log"), Is.EqualTo(replay));
        }

        [Test]
        public async Task PreviewSetup_UnknownCommandBlocksWithoutExecutingAndRunnerRemainsReusable()
        {
            int effects = 0;
            SoScenario root = NewScenarioInDatabase("FixUnknown", new CallbackCommand(() => effects++),
                Set("FixTail=true"));
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            ScenarioRunResult blocked = await _runner.PlayScenarioAsync(root, options);
            Assert.That(blocked.Status, Is.EqualTo(ScenarioRunStatus.PreviewSetupBlocked));
            Assert.That(blocked.Message, Does.Contain("no explicit safe setup rule"));
            Assert.That(effects, Is.Zero);
            Assert.That(_runner.Blackboard.GetBool("FixTail"), Is.False);
            Assert.That(_runner.IsRunning || _runner.IsPreviewSetup, Is.False);
            Assert.That((await _runner.PlayScenarioAsync(root)).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(effects, Is.EqualTo(1));
        }

        [TestCase("none")]
        [TestCase("unnamed")]
        [TestCase("revision")]
        [TestCase("target")]
        [TestCase("kind")]
        [TestCase("visit")]
        [TestCase("root")]
        [TestCase("removed")]
        [TestCase("unavailable")]
        [TestCase("schema")]
        public async Task PreviewSetup_RequiresExactDecisionAndNeverCallsChoiceUi(string corruption)
        {
            NewScenarioInDatabase("FixTarget");
            CommandChoice choice = Choice("FixTarget");
            // An unnamed option is identified by its position in the choice command.
            if (corruption == "unnamed") choice.Choices[0].ChoiceId = string.Empty;
            SoScenario root = NewScenarioInDatabase("FixDecision", choice, Set("FixTail=true"));
            int callbacks = 0;
            _runner.OnChoiceRequested = (_, _) => { callbacks++; return UniTask.FromResult(0); };
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            ScenarioRunResult first = await _runner.PlayScenarioAsync(root, options);
            Assert.That(first.Status, Is.EqualTo(ScenarioRunStatus.PreviewSetupBlocked));
            ScenarioPreviewChoice question = _runner.PendingPreviewChoice;
            Assert.That(question.Options[0].ChoiceId, corruption == "unnamed" ? Is.Empty : Is.EqualTo("FixChoice"));
            Assert.That(question.Options[0].OptionIndex, Is.Zero);
            ScenarioPreviewDecision answer = question.Location.Clone();
            answer.ChoiceId = question.Options[0].ChoiceId;
            answer.OptionIndex = question.Options[0].OptionIndex;
            answer.TargetScenarioId = "FixTarget";
            answer.TargetType = ScenarioTargetType.SoScenario;
            options.PreviewDecisions.Add(answer);
            switch (corruption)
            {
                case "revision": answer.SourceRevisionHash = "stale"; break;
                case "target": answer.TargetScenarioId = "changed"; break;
                case "kind": answer.TargetType = ScenarioTargetType.TextScenario; break;
                case "visit": answer.InvocationOrdinal++; break;
                case "root": answer.RootScenarioId = "AnotherRoot"; break;
                case "removed": choice.Choices.Clear(); break;
                case "unavailable":
                    choice.Choices[0].AvailabilityCondition = new ConditionGroup
                    {
                        Conditions = new List<ScenarioCondition> { new ScenarioCondition { VariableKey = "FixUnavailable", Operator = ConditionOperator.IsTrue } }
                    };
                    break;
                case "schema":
                    ScenarioBlackboardPreset defaultPreset = ScriptableObject.CreateInstance<ScenarioBlackboardPreset>();
                    _created.Add(defaultPreset);
                    SetSerializedField(_runner, "_defaultPreset", defaultPreset);
                    defaultPreset.Entries.Add(new BlackboardPresetEntry { Key = "FixNewSchemaKey", Type = VariableType.Int });
                    break;
            }
            ScenarioRunResult result = await _runner.PlayScenarioAsync(root, options);
            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.PreviewSetupBlocked));
            Assert.That(callbacks, Is.Zero);
            Assert.That(_runner.Blackboard.GetBool("FixTail"), Is.False);
            if (corruption == "none" || corruption == "unnamed")
            {
                Assert.That(result.Message, Does.Contain("leaves the root selection unreachable"));
                Assert.That(_runner.PendingPreviewChoice, Is.Null);
            }
            else Assert.That(_runner.PendingPreviewChoice, Is.Not.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task PreviewSetup_CancellationAndFailureSuppressTail(bool fail)
        {
            NewScenarioInDatabase("FixBlockedLeaf", new PreviewSetupStopCommand(fail));
            SoScenario root = NewScenarioInDatabase("FixSetupStop", new CommandNestScenario { TargetScenarioId = "FixBlockedLeaf" },
                Set("FixTail=true"));
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            if (fail) LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ScenarioRunner\].*Fix setup failure"));
            ScenarioRunResult result = await _runner.PlayScenarioAsync(root, options);
            Assert.That(result.Status, Is.EqualTo(fail ? ScenarioRunStatus.Failed : ScenarioRunStatus.Cancelled));
            Assert.That(_runner.Blackboard.GetBool("FixTail"), Is.False);
            Assert.That(_runner.IsRunning || _runner.IsPreviewSetup, Is.False);
        }

        [Test]
        public async Task ChoiceSet_AppliesOnPickBeforeTheTarget_AndRestoreDoesNotApplyAgain()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _database.InferredVariables.Add(new InferredVariable { Key = "FixGold", Type = VariableType.Int });
            _database.InferredVariables.Add(new InferredVariable { Key = "FixHasMap", Type = VariableType.Bool });
            int goldSeenByTarget = -1;
            NewScenarioInDatabase("FixShop", new CallbackCommand((runner, _) =>
            {
                goldSeenByTarget = runner.Blackboard.GetInt("FixGold");
                return UniTask.CompletedTask;
            }), new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" });
            CommandChoice choice = Choice("FixShop");
            choice.Choices[0].Assignments = Set("FixGold-=3; FixHasMap=true").Assignments;
            SoScenario source = NewScenarioInDatabase("FixMarket", Set("FixGold=10"), choice);
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);

            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Assert.That(goldSeenByTarget, Is.EqualTo(7));
            Assert.That(_runner.Blackboard.GetBool("FixHasMap"), Is.True);
            Assert.That(_runner.DecisionHistory, Has.Count.EqualTo(1));
            await _runner.StopScenarioAsync();
            await active;

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();
            Assert.That(restored.IsCompleted, Is.False);
            Assert.That(_runner.Blackboard.GetInt("FixGold"), Is.EqualTo(7), "Restore loads the saved blackboard and never repeats the write.");
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task PreviewInferredVariables_ReplaceTheDatabaseTypesForUnsavedEdits()
        {
            _runner.UsePreviewInferredVariables(new List<InferredVariable>
            {
                new InferredVariable { Key = "FixScore", Type = VariableType.Float },
            });

            ScenarioRunResult result = await _runner.PlayScenarioAsync(NewScenarioInDatabase("FixUnsaved", Set("FixScore=1; FixScore+=0.5")));

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.Blackboard.Variables["FixScore"], Is.EqualTo(1.5f));
        }

        [Test]
        public async Task ChoiceSet_FailingWriteRecordsNoDecisionAndRequestsNoTarget()
        {
            bool targetRan = false;
            NewScenarioInDatabase("FixShop", new CallbackCommand(() => targetRan = true));
            CommandChoice choice = Choice("FixShop");
            choice.Choices[0].Assignments = Set("FixHasMap=true; FixGold='rich'").Assignments;
            SoScenario source = NewScenarioInDatabase("FixMarket", Set("FixGold=10"), choice);
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[CommandChoice\].*could not set its variables"));
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ScenarioRunner\].*could not set its variables"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(source);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(_runner.Blackboard.Has("FixHasMap"), Is.False);
            Assert.That(_runner.Blackboard.GetInt("FixGold"), Is.EqualTo(10));
            Assert.That(_runner.DecisionHistory, Is.Empty);
            Assert.That(targetRan, Is.False);
        }

        [Test]
        public async Task PreviewSetup_StoredDecisionAppliesItsChoiceSetOnce()
        {
            NewScenarioInDatabase("FixTarget");
            CommandChoice choice = Choice("FixTarget");
            choice.Choices[0].Assignments = Set("FixPicked+=1").Assignments;
            SoScenario root = NewScenarioInDatabase("FixDecision", choice, Set("FixTail=true"));
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            await _runner.PlayScenarioAsync(root, options);
            ScenarioPreviewChoice question = _runner.PendingPreviewChoice;
            ScenarioPreviewDecision answer = question.Location.Clone();
            answer.ChoiceId = question.Options[0].ChoiceId;
            answer.OptionIndex = question.Options[0].OptionIndex;
            answer.TargetScenarioId = "FixTarget";
            answer.TargetType = ScenarioTargetType.SoScenario;
            options.PreviewDecisions.Add(answer);

            await _runner.PlayScenarioAsync(root, options);

            Assert.That(_runner.Blackboard.GetInt("FixPicked"), Is.EqualTo(1));
        }

        [Test]
        public async Task Restore_KeepsWrittenVariablesAndTakesCurrentDefaultsForTheRest()
        {
            ScenarioBlackboardPreset preset = UseDefaultPreset(
                new BlackboardPresetEntry { Key = "FixGold", Type = VariableType.Int, IntValue = 10 },
                new BlackboardPresetEntry { Key = "FixScore", Type = VariableType.Int },
                new BlackboardPresetEntry { Key = "FixLevel", Type = VariableType.Int, IntValue = 1 },
                new BlackboardPresetEntry { Key = "FixOld", Type = VariableType.Bool, BoolValue = true },
                new BlackboardPresetEntry { Key = "FixKind", Type = VariableType.Int });
            _database.InferredVariables.Add(new InferredVariable { Key = "FixInferred", Type = VariableType.Int });
            SequencerState saved = await CaptureAtCheckpointAsync(Set("FixGold=10; FixScore=7; FixOld=false; FixKind=4; FixInferred=5"));
            ScenarioBlackboard savedBlackboard = new ScenarioBlackboard();
            Assert.That(savedBlackboard.TryLoadFromJson(saved.BlackboardJson, true, out string loadError), Is.True, loadError);
            Assert.That(savedBlackboard.WrittenKeys, Is.EquivalentTo(new[] { "FixGold", "FixInferred", "FixKind", "FixOld", "FixScore" }));

            preset.Entries[0].IntValue = 50;
            preset.Entries[1].IntValue = 3;
            preset.Entries[2].IntValue = 2;
            preset.Entries.RemoveAt(3);
            preset.Entries[3].Type = VariableType.String;
            preset.Entries[3].StringValue = "none";
            preset.Entries.Add(new BlackboardPresetEntry { Key = "FixNew", Type = VariableType.String, StringValue = "hi" });
            ScenarioRunResult restored = await RestoreThroughCheckpointAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            ScenarioBlackboard blackboard = _runner.Blackboard;
            Assert.That(blackboard.GetInt("FixGold"), Is.EqualTo(10), "A variable written back to its default keeps the saved value.");
            Assert.That(blackboard.GetInt("FixScore"), Is.EqualTo(7));
            Assert.That(blackboard.GetInt("FixInferred"), Is.EqualTo(5));
            Assert.That(blackboard.GetInt("FixLevel"), Is.EqualTo(2), "An unwritten variable takes the current default.");
            Assert.That(blackboard.GetString("FixNew"), Is.EqualTo("hi"));
            Assert.That(blackboard.Has("FixOld"), Is.False, "A variable no longer defined is discarded.");
            Assert.That(restored.DiscardedVariables, Is.EqualTo(new[] { "FixOld" }));
            Assert.That(blackboard.GetString("FixKind"), Is.EqualTo("none"));
            Assert.That(restored.ResetVariables.Select(reset => (reset.Key, reset.SavedType, reset.CurrentType)),
                Is.EqualTo(new[] { ("FixKind", VariableType.Int, VariableType.String) }));
            Assert.That(blackboard.WrittenKeys, Is.EquivalentTo(new[] { "FixGold", "FixScore", "FixInferred" }));
        }

        [Test]
        public async Task Restore_ResetsAWrittenVariableWhoseInferredTypeChanged()
        {
            _database.InferredVariables.Add(new InferredVariable { Key = "FixGold", Type = VariableType.Int });
            SequencerState saved = await CaptureAtCheckpointAsync(Set("FixGold=10"));

            _database.InferredVariables[0].Type = VariableType.Bool;
            ScenarioRunResult restored = await RestoreThroughCheckpointAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_runner.Blackboard.Has("FixGold"), Is.False, "An inferred variable has no default, so it is left unset.");
            Assert.That(restored.ResetVariables.Select(reset => reset.Key), Is.EqualTo(new[] { "FixGold" }));
        }

        [Test]
        public async Task Restore_KeepsAnIntWrittenToAFloatVariable()
        {
            UseDefaultPreset(new BlackboardPresetEntry { Key = "FixAffinity", Type = VariableType.Float, FloatValue = 0.5f });
            _runner.Blackboard.SetInt("FixAffinity", 3);
            SequencerState saved = await CaptureAtCheckpointAsync();

            ScenarioRunResult restored = await RestoreThroughCheckpointAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_runner.Blackboard.Variables["FixAffinity"], Is.EqualTo(3f));
            Assert.That(restored.ResetVariables, Is.Empty);
        }

        [Test]
        public async Task Restore_KeepsValuesFromAPresetTheGameApplied()
        {
            UseDefaultPreset(new BlackboardPresetEntry { Key = "FixBonus", Type = VariableType.Int });
            ScenarioBlackboardPreset hardMode = ScriptableObject.CreateInstance<ScenarioBlackboardPreset>();
            _created.Add(hardMode);
            hardMode.Entries.Add(new BlackboardPresetEntry { Key = "FixBonus", Type = VariableType.Int, IntValue = 5 });
            _runner.ApplyPreset(hardMode);
            SequencerState saved = await CaptureAtCheckpointAsync();

            ScenarioRunResult restored = await RestoreThroughCheckpointAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_runner.Blackboard.GetInt("FixBonus"), Is.EqualTo(5));
        }

        [Test]
        public void Blackboard_JsonKeepsWrittenFlagsAndLeavesCurrentDefaultsInPlace()
        {
            ScenarioBlackboard saved = new ScenarioBlackboard();
            saved.SetDefault("FixLevel", 1);
            saved.SetInt("FixGold", 9);
            ScenarioBlackboard loaded = new ScenarioBlackboard();
            loaded.SetDefault("FixLevel", 2);

            loaded.LoadFromJson(saved.ToJson());

            Assert.That(loaded.GetInt("FixLevel"), Is.EqualTo(2), "A saved default doesn't replace the current one.");
            Assert.That(loaded.GetInt("FixGold"), Is.EqualTo(9));
            Assert.That(loaded.WrittenKeys, Is.EquivalentTo(new[] { "FixGold" }));
        }

        [Test]
        public void Blackboard_PresetDefaultsAndRemovedVariablesDoNotCountAsWritten()
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            blackboard.SetDefault("FixDefault", 1);
            blackboard.SetInt("FixWritten", 1);
            blackboard.SetInt("FixRemoved", 1);
            blackboard.Remove("FixRemoved");
            blackboard.SetInt("FixReset", 2);
            blackboard.SetDefault("FixReset", 0);

            Assert.That(blackboard.WrittenKeys, Is.EquivalentTo(new[] { "FixWritten" }));
            blackboard.Clear();
            Assert.That(blackboard.WrittenKeys, Is.Empty);
        }

        [TestCase(12, false, "FixRich")]
        [TestCase(12, true, "FixPoor")]
        [TestCase(3, false, "FixPoor")]
        public async Task IfCondition_PicksTheBranchFromCurrentValues(int gold, bool hasMap, string expected)
        {
            string reached = null;
            NewScenarioInDatabase("FixRich", new CallbackCommand(() => reached = "FixRich"));
            NewScenarioInDatabase("FixPoor", new CallbackCommand(() => reached = "FixPoor"));
            SoScenario root = NewScenarioInDatabase("FixIf", Set($"FixGold={gold}; FixHasMap={(hasMap ? "true" : "false")}"),
                new CommandGoToBranch
                {
                    Condition = new ConditionGroup { Expression = "FixGold >= 10 && !FixHasMap" },
                    ScenarioIdIfTrue = "FixRich",
                    ScenarioIdIfFalse = "FixPoor",
                });

            ScenarioRunResult result = await _runner.PlayScenarioAsync(root);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(reached, Is.EqualTo(expected));
            ScenarioTraceEvent trace = _runner.TraceHistory.Last(item => item.Kind == ScenarioTraceEventKind.ConditionEvaluated);
            Assert.That(trace.ConditionEvaluation.Reads.Select(read => read.Key), Is.EqualTo(new[] { "FixGold", "FixHasMap" }.Take(gold >= 10 ? 2 : 1)));
        }

        [Test]
        public async Task IfCondition_ThatCannotBeEvaluatedStopsTheRunBeforeEitherTarget()
        {
            bool targetRan = false;
            NewScenarioInDatabase("FixTarget", new CallbackCommand(() => targetRan = true));
            SoScenario root = NewScenarioInDatabase("FixIfError", Set("FixGold=5; FixZero=0"),
                new CommandGoToBranch
                {
                    Condition = new ConditionGroup { Expression = "FixGold / FixZero > 1" },
                    ScenarioIdIfTrue = "FixTarget",
                    ScenarioIdIfFalse = "FixTarget",
                });
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ScenarioExpression\].*divides by zero"));
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ScenarioRunner\].*could not be evaluated"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(root);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(targetRan, Is.False);
        }

        [Test]
        public async Task Random_SeedRepeatsRolls_AndRestoreContinuesTheSavedSequence()
        {
            AddNarrator();
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _database.InferredVariables.Add(new InferredVariable { Key = "FixFirst", Type = VariableType.Int });
            _database.InferredVariables.Add(new InferredVariable { Key = "FixSecond", Type = VariableType.Int });
            SoScenario source = NewScenarioInDatabase("FixDice", Set("FixFirst = random(1, 1000)"),
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" },
                Set("FixSecond = random(1, 1000)"));
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            var expected = new ScenarioRandom(5u);
            int firstRoll = expected.NextInt(1, 1000);
            int secondRoll = expected.NextInt(1, 1000);

            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source, new ScenarioRunOptions { RandomSeed = 5u }).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured));
            Assert.That(capture.State.EngineVersion, Is.EqualTo(ScenarioEngineRelease.Version));
            Assert.That(capture.State.RandomState, Is.EqualTo(_runner.RandomState));
            Assert.That(_runner.Blackboard.GetInt("FixFirst"), Is.EqualTo(firstRoll));
            await _runner.StopScenarioAsync();
            await active;

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(capture.State).AsTask();
            advance.TrySetResult();
            Assert.That((await restored).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.Blackboard.GetInt("FixFirst"), Is.EqualTo(firstRoll), "Restore never rolls the saved @set again.");
            Assert.That(_runner.Blackboard.GetInt("FixSecond"), Is.EqualTo(secondRoll));
        }

        private ScenarioBlackboardPreset UseDefaultPreset(params BlackboardPresetEntry[] entries)
        {
            ScenarioBlackboardPreset preset = ScriptableObject.CreateInstance<ScenarioBlackboardPreset>();
            _created.Add(preset);
            preset.Entries.AddRange(entries);
            SetSerializedField(_runner, "_defaultPreset", preset);
            _runner.ApplyPreset(preset);
            return preset;
        }

        private async Task<SequencerState> CaptureAtCheckpointAsync(params CommandBase[] commandsBeforeCheckpoint)
        {
            AddNarrator();
            List<CommandBase> commands = new List<CommandBase>(commandsBeforeCheckpoint)
            {
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Checkpoint" },
            };
            SoScenario source = NewScenarioInDatabase("FixCheckpoint", commands.ToArray());
            UniTaskCompletionSource never = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => never.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(source).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await active;
            return capture.State;
        }

        private async Task<ScenarioRunResult> RestoreThroughCheckpointAsync(SequencerState saved)
        {
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            return await _runner.RestoreStateAsync(saved);
        }

        private void AddNarrator()
        {
            _database.Characters = TestCharacterCasts.With(new CharacterRecord("NAR", "NAR"));
            _created.Add(_database.Characters);
            _runner.SetCommandPreparer(new EmptyCommandPreparer());
        }

        private SoScenario NewScenarioInDatabase(string id, params CommandBase[] commands)
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            _database.SoScenarios.Add(id, scenario);
            return scenario;
        }

        private TextScenario NewTextScenarioInDatabase(string id, string source)
        {
            TextAsset asset = new TextAsset(source) { name = id };
            _created.Add(asset);
            _database.TextScenarios.Add(id, asset);
            return _database.GetTextScenario(id);
        }

        private void RenameInDatabase(string oldId, string newId)
        {
            if (_database.SoScenarios.Remove(oldId, out SoScenario asset))
            {
                asset.ScenarioId = newId;
                _database.SoScenarios.Add(newId, asset);
            }
            else if (_database.TextScenarios.Remove(oldId, out TextAsset text))
            {
                _database.TextScenarios.Add(newId, text);
            }

            _database.ClearParsedTextCache();
            _database.RecordRename(oldId, newId);
        }

        private static void SetSerializedField(Object target, string field, object value)
        {
            using SerializedObject serialized = new SerializedObject(target);
            SerializedProperty property = serialized.FindProperty(field);
            Assert.That(property, Is.Not.Null, $"{target.GetType().Name} has no serialized field '{field}'");
            property.boxedValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private SequencerState State(SoScenario scenario) => new SequencerState
        {
            EngineVersion = ScenarioEngineRelease.Version,
            DatabaseIdentity = _database.DatabaseIdentity,
            RenameLogDigest = _database.DigestOfRenames(0),
            GameVersion = _runner.GameVersion,
            BlackboardJson = "[]",
            CallStack = new List<ScenarioFrame>
            {
                new ScenarioFrame { ScenarioId = scenario.ScenarioId, CommandFingerprint = ScenarioCommandFingerprints.Of(scenario.Commands[0], _database) },
            },
            InvocationCounts = new List<ScenarioInvocationCount>
            {
                new ScenarioInvocationCount { ScenarioId = scenario.ScenarioId, Count = 1 },
            },
        };

        private static CommandSetVariable Set(string assignments)
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(assignments, out List<VariableAssignment> parsed, out string error),
                Is.True, error);
            return new CommandSetVariable { Assignments = parsed };
        }

        private static CommandChoice Choice(string target) => new CommandChoice
        {
            Choices = new List<ChoiceEntry>
            {
                new ChoiceEntry { ChoiceId = "FixChoice", Label = "Fix option", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = target },
            },
        };
    }
}