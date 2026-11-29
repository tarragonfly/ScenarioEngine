using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEngine;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class SavedPositionRestoreTests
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
        public async Task EditInAnotherLine_ResumesAtTheSavedLine()
        {
            SoScenario root = NewScenario("Root", Line("First"), Line("Second"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            ((CommandTextDialogue)root.Commands[0]).DialogueLine = "First, rewritten";

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
            Assert.That(restored.MovedFrames, Is.Empty);
        }

        [Test]
        public async Task TypoFixedInTheSavedLine_ResumesOnTheEditedLine()
        {
            SoScenario root = NewScenario("Root", Line("First"), Line("Second"), Line("Saevd"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saevd");
            ((CommandTextDialogue)root.Commands[2]).DialogueLine = "Saved";

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
            AssertMoved(restored, ("Root", 2, ScenarioFrameMoveReason.ResumedAfterEarlierCommand));
        }

        [TestCase("inserted", 3, new[] { "Saved", "Last" })]
        [TestCase("removed", 1, new[] { "Saved", "Last" })]
        [TestCase("reordered", 1, new[] { "Saved", "Second", "Last" })]
        public async Task LinesInsertedRemovedOrReordered_FindTheSavedLineByContent(string edit, int foundIndex, string[] expected)
        {
            SoScenario root = NewScenario("Root", Line("First"), Line("Second"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            if (edit == "inserted") root.Commands.Insert(0, Line("A new opening line"));
            if (edit == "removed") root.Commands.RemoveAt(0);
            if (edit == "reordered") (root.Commands[1], root.Commands[2]) = (root.Commands[2], root.Commands[1]);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(expected));
            AssertMoved(restored, ("Root", foundIndex, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task RepeatedIdenticalLines_PickTheRepeatWhoseNeighborsMatch()
        {
            SoScenario root = NewScenario("Root", Line("Intro"), Line("Again"), Line("After the first"), Line("Again"),
                Line("After the second"));
            SequencerState saved = await SaveAtLineAsync(root, "Again", 2);
            root.Commands.Insert(0, Line("A new opening line"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Again", "After the second" }));
            AssertMoved(restored, ("Root", 4, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task SavedLineAndEveryEarlierLineRewritten_StartsTheScenarioFromItsFirstCommand()
        {
            SoScenario root = NewScenario("Root", Line("Saved"), Line("Next"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            ((CommandTextDialogue)root.Commands[0]).DialogueLine = "Rewritten";

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Rewritten", "Next" }));
            AssertMoved(restored, ("Root", 0, ScenarioFrameMoveReason.ResumedAtScenarioStart));
        }

        [Test]
        public async Task NestCommandMoved_ResumesTheNestedScenarioUnderIt()
        {
            NewScenario("Child", Line("In the child"), Line("Child end"));
            SoScenario root = NewScenario("Root", Line("Before"), Nest("Child"), Line("After"));
            SequencerState saved = await SaveAtLineAsync(root, "In the child");
            root.Commands.Insert(0, Line("A new opening line"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the child", "Child end", "After" }));
            AssertMoved(restored, ("Root", 2, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task NestCommandRemoved_ResumesTheParentAndLeavesOutTheNestedScenario()
        {
            NewScenario("Child", Line("In the child"));
            SoScenario root = NewScenario("Root", Line("Before"), Nest("Child"), Line("After"));
            SequencerState saved = await SaveAtLineAsync(root, "In the child");
            root.Commands.RemoveAt(1);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "After" }));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("Child", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task DeletedNestedScenario_ResumesTheParentAfterItsNestCommand()
        {
            NewScenario("Grandchild", Line("In the grandchild"));
            NewScenario("Child", Nest("Grandchild"), Line("Child end"));
            SoScenario root = NewScenario("Root", Line("Before"), Nest("Child"), Line("After"));
            SequencerState saved = await SaveAtLineAsync(root, "In the grandchild");
            _database.SoScenarios.Remove("Child");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "After" }));
            AssertMoved(restored,
                ("Root", 2, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                ("Child", -1, ScenarioFrameMoveReason.ScenarioRemoved),
                ("Grandchild", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task DeletedNestedScenarioAtTheLastCommand_FinishesTheParent()
        {
            NewScenario("Child", Line("In the child"));
            NewScenario("Middle", Line("Middle start"), Nest("Child"));
            SoScenario root = NewScenario("Root", Nest("Middle"), Line("Back in root"));
            SequencerState saved = await SaveAtLineAsync(root, "In the child");
            _database.SoScenarios.Remove("Child");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Back in root" }));
        }

        [Test]
        public async Task DeletedRootScenario_StartsOverWithTheSavedVariablesAndSceneEffects()
        {
            GameObject hall = new GameObject("Hall");
            _created.Add(hall);
            GameObject door = new GameObject("Door");
            door.transform.SetParent(hall.transform);
            GameObject gate = new GameObject("Gate");
            gate.transform.SetParent(hall.transform);
            SoScenario root = NewScenario("Root", Set("Gold=7"), new CommandSetGameObject { Target = door, IsActive = false },
                Line("Saved"), new CommandSetGameObject { Target = gate, IsActive = false }, Line("Later"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            _database.SoScenarios.Remove("Root");
            await _runner.PlayScenarioAsync(NewScenario("Other", new CommandSetGameObject { Target = gate, IsActive = false }));
            door.SetActive(true);
            _runner.Blackboard.SetInt("Gold", 1);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.StartOver), restored.Message);
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(7));
            Assert.That(door.activeSelf, Is.False);
            Assert.That(gate.activeSelf, Is.True);
            Assert.That(_runner.IsRunning, Is.False);
            Assert.That(_played, Is.Empty);
            AssertMoved(restored, ("Root", -1, ScenarioFrameMoveReason.ScenarioRemoved));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task SavedNestNoLongerATarget_CountsAsMovedAndTheParentContinues(bool insertLineBefore)
        {
            NewScenario("Left", Line("On the left"));
            NewScenario("Right", Line("On the right"));
            CommandChoice choice = new CommandChoice { NestsTarget = true };
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "Go", Label = "Go", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Left" });
            SoScenario root = NewScenario("Root", choice, Line("After the choice"));
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            SequencerState saved = await SaveAtLineAsync(root, "On the left");
            choice.Choices[0].SoScenarioId = "Right";
            if (insertLineBefore) root.Commands.Insert(0, Line("A new opening line"));
            int choiceIndex = insertLineBefore ? 1 : 0;

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "After the choice" }));
            AssertMoved(restored,
                ("Root", choiceIndex + 1, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                ("Left", -1, ScenarioFrameMoveReason.NoLongerANestTarget));
            Assert.That(restored.MovedFrames.Select(moved => moved.SavedCommandIndex), Is.EqualTo(new[] { 0, 0 }));
        }

        [Test]
        public async Task CompletedChoiceWhosePickedOptionWasRemoved_AsksTheChoiceAgain()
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
            choice.Choices[0].SoScenarioId = "Right";
            int choiceRequests = 0;
            _runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequests++;
                return UniTask.FromResult(0);
            };

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(choiceRequests, Is.EqualTo(1));
            Assert.That(_played, Is.EqualTo(new[] { "Right" }));
            AssertMoved(restored, ("Root", 0, ScenarioFrameMoveReason.PickedOptionRemoved));
        }

        [Test]
        public async Task CaptureStoresTheCommandFingerprintAndThreeNeighborsEachSide()
        {
            SoScenario root = NewScenario("Root", Line("One"), Line("Two"), Line("Three"), Line("Four"), Line("Saved"),
                Line("Six"), Nest("Child"));
            NewScenario("Child", Line("Child"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            ScenarioFrame frame = saved.CallStack.Single();
            Assert.That(frame.CommandFingerprint, Is.EqualTo(ScenarioCommandFingerprints.Of(root.Commands[4])));
            Assert.That(frame.CommandFingerprint, Does.StartWith("CommandTextDialogue|~l."));
            Assert.That(frame.FingerprintsBefore, Is.EqualTo(root.Commands.Skip(1).Take(3).Select(ScenarioCommandFingerprints.Of)));
            Assert.That(frame.FingerprintsAfter, Is.EqualTo(new[]
            {
                ScenarioCommandFingerprints.Of(root.Commands[5]), "CommandNestScenario|Child",
            }));
        }

        private static void AssertMoved(ScenarioRunResult result, params (string scenarioId, int commandIndex, ScenarioFrameMoveReason reason)[] expected)
        {
            Assert.That(result.MovedFrames.Select(moved => (moved.ScenarioId, moved.CommandIndex, moved.Reason)), Is.EqualTo(expected));
        }

        private async Task<SequencerState> SaveAtLineAsync(SoScenario root, string line, int occurrence = 1)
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

        private static CommandNestScenario Nest(string target) => new CommandNestScenario { TargetScenarioId = target };

        private static CommandTextDialogue Line(string text) =>
            new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = text };

        private static CommandSetVariable Set(string assignments)
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(assignments, out List<VariableAssignment> parsed, out string error),
                Is.True, error);
            return new CommandSetVariable { Assignments = parsed };
        }
    }
}
