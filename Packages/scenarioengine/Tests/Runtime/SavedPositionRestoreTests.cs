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
            _database.InferredVariables.Add(new InferredVariable { Key = "Gold", Type = VariableType.Int });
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
            AssertMoved(restored, ("Root", 2, ScenarioFrameMoveReason.CommandChanged));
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
        public async Task RepeatAtTheSavedIndex_LosesToTheRepeatWhoseNeighborsMatch()
        {
            SoScenario root = NewScenario("Root", Line("Intro"), Line("Again"), Line("Between"), Line("Again"), Line("End"));
            SequencerState saved = await SaveAtLineAsync(root, "Again", 2);
            root.Commands.InsertRange(0, new CommandBase[] { Line("New first line"), Line("New second line") });

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Again", "End" }));
            AssertMoved(restored, ("Root", 5, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task FirstLineRewritten_ResumesOnTheRewrittenLine()
        {
            SoScenario root = NewScenario("Root", Line("Saved"), Line("Next"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            ((CommandTextDialogue)root.Commands[0]).DialogueLine = "Rewritten";

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Rewritten", "Next" }));
            AssertMoved(restored, ("Root", 0, ScenarioFrameMoveReason.CommandChanged));
        }

        [Test]
        public async Task SavedLineReplacedByAnotherKindOfCommand_StartsTheScenarioFromItsFirstCommand()
        {
            SoScenario root = NewScenario("Root", Line("Saved"), Line("Next"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            root.Commands[0] = Set("Gold=3");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Next" }));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(3));
            AssertMoved(restored, ("Root", 0, ScenarioFrameMoveReason.ResumedAtScenarioStart));
        }

        [Test]
        public async Task RetargetedNestCommand_ContinuesAfterItWithoutNestingTheNewTarget()
        {
            NewScenario("Child", Line("In the child"));
            NewScenario("Other", Line("In the other scenario"));
            SoScenario root = NewScenario("Root", Line("Before"), Nest("Child"), Line("After"));
            SequencerState saved = await SaveAtLineAsync(root, "In the child");
            ((CommandNestScenario)root.Commands[1]).TargetScenarioId = "Other";

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "After" }));
            AssertMoved(restored,
                ("Root", 2, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                ("Child", -1, ScenarioFrameMoveReason.NoLongerANestTarget));
        }

        [Test]
        public async Task DeletedRootScenario_ResumesTheDeepestNestedScenarioThatStillExists()
        {
            NewScenario("Grandchild", Line("In the grandchild"), Line("Grandchild end"));
            NewScenario("Child", Nest("Grandchild"), Line("Child end"));
            SoScenario root = NewScenario("Root", Nest("Child"), Line("Back in root"));
            SequencerState saved = await SaveAtLineAsync(root, "In the grandchild");
            _database.SoScenarios.Remove("Root");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the grandchild", "Grandchild end", "Child end" }));
            AssertMoved(restored, ("Root", -1, ScenarioFrameMoveReason.ScenarioRemoved));
        }

        [Test]
        public async Task DeletedRootAndMiddleScenario_LeaveOutTheFramesAboveTheLastRemovedOne()
        {
            NewScenario("Grandchild", Line("In the grandchild"));
            NewScenario("Child", Nest("Grandchild"), Line("Child end"));
            NewScenario("Middle", Nest("Child"), Line("Middle end"));
            SoScenario root = NewScenario("Root", Nest("Middle"));
            SequencerState saved = await SaveAtLineAsync(root, "In the grandchild");
            _database.SoScenarios.Remove("Root");
            _database.SoScenarios.Remove("Child");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the grandchild" }));
            AssertMoved(restored,
                ("Root", -1, ScenarioFrameMoveReason.ScenarioRemoved),
                ("Middle", -1, ScenarioFrameMoveReason.LeftOutAboveRemovedScenario),
                ("Child", -1, ScenarioFrameMoveReason.ScenarioRemoved));
        }

        [Test]
        public async Task DeletedRootAndLeaf_ResumesTheSurvivingMiddleAfterItsNestCommand()
        {
            NewScenario("Leaf", Line("In the leaf"));
            NewScenario("Middle", Nest("Leaf"), Line("Middle end"));
            SoScenario root = NewScenario("Root", Nest("Middle"), Line("Back in root"));
            SequencerState saved = await SaveAtLineAsync(root, "In the leaf");
            _database.SoScenarios.Remove("Root");
            _database.SoScenarios.Remove("Leaf");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Middle end" }));
            AssertMoved(restored,
                ("Root", -1, ScenarioFrameMoveReason.ScenarioRemoved),
                ("Middle", 1, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                ("Leaf", -1, ScenarioFrameMoveReason.ScenarioRemoved));
        }

        [Test]
        public async Task ParentRenamedOntoItsDeletedChild_ResumesTheParentAfterItsNestCommand()
        {
            NewScenario("Child", Line("In the child"));
            SoScenario parent = NewScenario("Parent", Nest("Child"), Line("Parent end"));
            SequencerState saved = await SaveAtLineAsync(parent, "In the child");
            _database.SoScenarios.Remove("Child");
            _database.SoScenarios.Remove("Parent");
            parent.ScenarioId = "Child";
            _database.SoScenarios.Add("Child", parent);
            _database.RecordRename("Parent", "Child");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Parent end" }));
            AssertMoved(restored,
                ("Child", 1, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                ("Child", -1, ScenarioFrameMoveReason.ScenarioRemoved));
        }

        [Test]
        public async Task RemovedNestCommand_RunsTheNextNestCommandInsteadOfTakingItForAnEdit()
        {
            NewScenario("First", Line("In the first"));
            NewScenario("Second", Line("In the second"));
            SoScenario root = NewScenario("Root", Line("Intro"), Nest("First"), Nest("Second"), Line("End"));
            SequencerState saved = await SaveAtLineAsync(root, "In the first");
            root.Commands.RemoveAt(1);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the second", "End" }));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("First", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task StartOver_ThatANewerRunReplaces_DoesNotReportStartOver()
        {
            SoScenario root = NewScenario("Root", Set("Gold=7"), Line("Saved"));
            SoScenario other = NewScenario("Other", Line("Other line"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            _database.SoScenarios.Remove("Root");
            Task<ScenarioRunResult> newer = null;
            _runner.Blackboard.OnCleared += () => newer ??= _runner.PlayScenarioAsync(other).AsTask();

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(newer, Is.Not.Null);
            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Replaced), restored.Message);
            Assert.That((await newer).Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_runner.LastResult.Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public void PlayTextScenarioFingerprint_UsesTheCatalogIdOfItsAsset()
        {
            TextAsset asset = new TextAsset("NAR: Played") { name = "AssetName" };
            _created.Add(asset);
            _database.TextScenarios.Add("Registered", asset);

            string fingerprint = ScenarioCommandFingerprints.Of(new CommandPlayTextScenario { ScenarioAsset = asset }, _database);

            Assert.That(fingerprint, Is.EqualTo("CommandPlayTextScenario|Registered"));
        }

        [Test]
        public async Task EditedBranchThatNowMatchesTheNextBranch_StillResumesItsSavedChild()
        {
            NewScenario("A", Set("Gold=20"), Line("In A"));
            NewScenario("B", Line("In B"));
            NewScenario("C", Line("In C"));
            SoScenario root = NewScenario("Root", Set("Gold=5"), NestBranch("A", "B"), NestBranch("A", "C"), Line("End"));
            SequencerState saved = await SaveAtLineAsync(root, "In A");
            ((CommandNestScenarioBranch)root.Commands[1]).ScenarioIdIfFalse = "C";

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In A", "In C", "End" }));
            AssertMoved(restored, ("Root", 1, ScenarioFrameMoveReason.CommandChanged));
        }

        [Test]
        public async Task RemovedSecondVisitOfARepeatedNest_DoesNotResumeUnderTheFirstVisit()
        {
            NewScenario("A", Line("In A"));
            SoScenario root = NewScenario("Root", Nest("A"), Set("Gold+=1"), Nest("A"), Line("End"));
            _runner.Blackboard.SetInt("Gold", 0);
            SequencerState saved = await SaveAtLineAsync(root, "In A", 2);
            root.Commands.RemoveAt(2);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "End" }));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(1));
            AssertMoved(restored,
                ("Root", 2, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("A", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task ChildAndParentRenamedOntoTheSameIdInTurn_ResumesTheParent()
        {
            SoScenario child = NewScenario("Child", Line("In the child"));
            SoScenario parent = NewScenario("Parent", Nest("Child"), Line("Parent end"));
            SequencerState saved = await SaveAtLineAsync(parent, "In the child");
            RenameInDatabase(child, "Final");
            ((CommandNestScenario)parent.Commands[0]).TargetScenarioId = "Final";
            _database.SoScenarios.Remove("Final");
            RenameInDatabase(parent, "Final");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Parent end" }));
            AssertMoved(restored,
                ("Final", 1, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                ("Child", -1, ScenarioFrameMoveReason.ScenarioRemoved));
        }

        [Test]
        public async Task CompletedPickWhoseIdARenameTook_AsksTheChoiceAgain()
        {
            NewScenario("Ending", Line("The old ending"));
            NewScenario("Other", Line("Other line"));
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "Go", Label = "Go", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Ending" });
            SoScenario start = NewScenario("Start", choice);
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            ScenarioStateCaptureResult capture = null;
            _runner.OnDecisionRecorded += _ => capture = _runner.CaptureStateAsync().GetAwaiter().GetResult();
            await _runner.PlayScenarioAsync(start);
            Assert.That(capture.State.PickedChoiceTargetId, Is.EqualTo("Ending"));
            _database.SoScenarios.Remove("Ending");
            choice.Choices[0].SoScenarioId = "Other";
            RenameInDatabase(start, "Ending");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Other line" }));
            AssertMoved(restored, ("Ending", 0, ScenarioFrameMoveReason.PickedChoiceAskedAgain));
        }

        [Test]
        public async Task ParentRenamedOntoItsDeletedChildThenRenamedAgain_ResumesTheParent()
        {
            SoScenario child = NewScenario("B", Line("In B"));
            SoScenario parent = NewScenario("A", Nest("B"), Line("A end"));
            SequencerState saved = await SaveAtLineAsync(parent, "In B");
            _created.Remove(child);
            _database.SoScenarios.Remove("B");
            RenameInDatabase(parent, "B");
            RenameInDatabase(parent, "C");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "A end" }));
            AssertMoved(restored,
                ("C", 1, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                ("B", -1, ScenarioFrameMoveReason.ScenarioRemoved));
        }

        [Test]
        public async Task DeletedLineBetweenRepeatedNests_ResumesUnderTheSavedSecondNest()
        {
            NewScenario("A", Line("In A"));
            SoScenario root = NewScenario("Root", Nest("A"), Line("Between"), Nest("A"), Line("Between"));
            SequencerState saved = await SaveAtLineAsync(root, "In A", 2);
            root.Commands.RemoveAt(1);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In A", "Between" }));
            AssertMoved(restored, ("Root", 1, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task RemovedNestWithFourLinesInsertedAfterTheNextNest_RunsTheNextNest()
        {
            NewScenario("A", Line("In A"));
            NewScenario("B", Line("In B"));
            SoScenario root = NewScenario("Root", Line("Intro"), Nest("A"), Nest("B"), Line("End"));
            SequencerState saved = await SaveAtLineAsync(root, "In A");
            root.Commands.RemoveAt(1);
            root.Commands.InsertRange(2, new CommandBase[] { Line("First added"), Line("Second added"), Line("Third added"), Line("Fourth added") });

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In B", "First added", "Second added", "Third added", "Fourth added", "End" }));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("A", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task RemovedNestWithALineInsertedAfterTheNextNest_RunsTheNextNest()
        {
            NewScenario("A", Line("In A"));
            NewScenario("B", Line("In B"));
            SoScenario root = NewScenario("Root", Line("Intro"), Nest("A"), Nest("B"), Line("X"), Line("Y"));
            SequencerState saved = await SaveAtLineAsync(root, "In A");
            root.Commands.RemoveAt(1);
            root.Commands.Insert(2, Line("Inserted"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In B", "Inserted", "X", "Y" }));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("A", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task NestRenamedOntoTheDeletedSavedTarget_RunsInsteadOfBeingTakenForIt()
        {
            NewScenario("B", Line("In B"));
            SoScenario c = NewScenario("C", Line("In C"));
            SoScenario root = NewScenario("Root", Line("Intro"), Nest("B"), Nest("C"), Line("End"));
            SequencerState saved = await SaveAtLineAsync(root, "In B");
            _database.SoScenarios.Remove("B");
            root.Commands.RemoveAt(1);
            ((CommandNestScenario)root.Commands[1]).TargetScenarioId = "B";
            RenameInDatabase(c, "B");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In C", "End" }));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("B", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task DeletedSecondOfTwoAdjacentNests_DoesNotResumeUnderTheFirst()
        {
            NewScenario("X", Line("In X"));
            SoScenario root = NewScenario("Root", Line("Intro"), Line("Setup"), Nest("X"), Nest("X"), Line("End"));
            SequencerState saved = await SaveAtLineAsync(root, "In X", 2);
            root.Commands.RemoveAt(3);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "End" }));
            AssertMoved(restored,
                ("Root", 3, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("X", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task RemovedNestBeforeARepeatedNest_RunsBothVisitsOfTheRepeatedNest()
        {
            NewScenario("A", Line("In A"));
            NewScenario("B", Line("In B"));
            SoScenario root = NewScenario("Root", Line("Intro"), Nest("A"), Nest("B"), Line("Interlude"), Nest("B"), Line("End"));
            SequencerState saved = await SaveAtLineAsync(root, "In A");
            root.Commands.RemoveAt(1);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In B", "Interlude", "In B", "End" }));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("A", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task LineInsertedAfterTheSavedLine_KeepsTheSavedLineAheadOfItsLaterRepeat()
        {
            SoScenario root = NewScenario("Root", Line("Ready?"), Set("Gold+=1"), Line("Ready?"), Set("Gold+=1"), Line("End"));
            _runner.Blackboard.SetInt("Gold", 0);
            SequencerState saved = await SaveAtLineAsync(root, "Ready?");
            root.Commands.Insert(1, Line("Inserted"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Ready?", "Inserted", "Ready?", "End" }));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(2));
            Assert.That(restored.MovedFrames, Is.Empty);
        }

        [Test]
        public async Task DeletedNestingChoice_OffersTheNextChoiceWithTheSameLabels()
        {
            NewScenario("A", Line("In A"));
            NewScenario("B", Line("In B"));
            NewScenario("C", Line("In C"));
            NewScenario("D", Line("In D"));
            SoScenario root = NewScenario("Root", Line("Intro"), NestingChoice("A", "B"), NestingChoice("C", "D"), Line("End"));
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            SequencerState saved = await SaveAtLineAsync(root, "In A");
            root.Commands.RemoveAt(1);
            int choiceRequests = 0;
            _runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequests++;
                return UniTask.FromResult(0);
            };

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(choiceRequests, Is.EqualTo(1));
            Assert.That(_played, Is.EqualTo(new[] { "In C", "End" }));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("A", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [Test]
        public async Task LineInsertedBeforeARepeatedNest_ResumesTheSavedChildWithoutReplayingIt()
        {
            NewScenario("Child", Set("Gold+=1"), Line("In the child"), Line("Child end"));
            SoScenario root = NewScenario("Root", Nest("Child"), Line("Interlude"), Nest("Child"));
            _runner.Blackboard.SetInt("Gold", 0);
            SequencerState saved = await SaveAtLineAsync(root, "In the child");
            root.Commands.Insert(0, Line("A new opening line"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the child", "Child end", "Interlude", "In the child", "Child end" }));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(2));
            AssertMoved(restored, ("Root", 1, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task LineInsertedBeforeARepeatedNestAfterThreeEarlierLines_ResumesTheSavedChild()
        {
            NewScenario("Child", Set("Gold+=1"), Line("In the child"), Line("Child end"));
            SoScenario root = NewScenario("Root", Line("One"), Line("Two"), Line("Three"), Nest("Child"), Line("Interlude"), Nest("Child"));
            _runner.Blackboard.SetInt("Gold", 0);
            SequencerState saved = await SaveAtLineAsync(root, "In the child");
            root.Commands.Insert(3, Line("Inserted"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the child", "Child end", "Interlude", "In the child", "Child end" }));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(2));
            AssertMoved(restored, ("Root", 4, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task DeletedLineBeforeASecondNestVisit_ResumesThatVisitAndEverythingAfterIt()
        {
            NewScenario("Child", Line("In the child"));
            SoScenario root = NewScenario("Root", Nest("Child"), Line("B"), Nest("Child"), Line("C"), Line("D"), Line("B"), Line("C"),
                Line("D"), Line("B"));
            SequencerState saved = await SaveAtLineAsync(root, "In the child", 2);
            root.Commands.RemoveAt(1);

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the child", "C", "D", "B", "C", "D", "B" }));
            AssertMoved(restored, ("Root", 1, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex));
        }

        [Test]
        public async Task PlayedScenarioReplacedUnderTheSameId_DoesNotMatchTheNewCallToIt()
        {
            TextAsset played = new TextAsset("NAR: In the played scenario\n") { name = "Played" };
            _created.Add(played);
            _database.TextScenarios.Add("Played", played);
            SoScenario root = NewScenario("Root", Line("Intro"), new CommandPlayTextScenario { ScenarioAsset = played }, Set("Gold=5"), Line("End"));
            _database.SetScenarioAssetGuids(new Dictionary<string, string> { ["Root"] = "root-asset", ["Played"] = "played-asset" });
            SequencerState saved = await SaveAtLineAsync(root, "In the played scenario");
            TextAsset replacement = new TextAsset("NAR: In the replacement\n") { name = "Played" };
            _created.Add(replacement);
            _database.TextScenarios["Played"] = replacement;
            _database.ClearParsedTextCache();
            _database.SetScenarioAssetGuids(new Dictionary<string, string> { ["Root"] = "root-asset", ["Played"] = "replacement-asset" });
            root.Commands.RemoveAt(1);
            root.Commands.Insert(2, new CommandPlayTextScenario { ScenarioAsset = replacement });

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "In the replacement", "End" }));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(5));
            AssertMoved(restored,
                ("Root", 1, ScenarioFrameMoveReason.ResumedAfterEarlierCommand),
                ("Played", -1, ScenarioFrameMoveReason.ParentFrameMoved));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ScenarioReplacedByAnotherAssetUnderTheSameId_CountsAsRemoved(bool replaced)
        {
            NewScenario("Child", Line("In the child"));
            SoScenario root = NewScenario("Root", Nest("Child"), Line("After"));
            _database.SetScenarioAssetGuids(new Dictionary<string, string> { ["Root"] = "root-asset", ["Child"] = "child-asset" });
            SequencerState saved = await SaveAtLineAsync(root, "In the child");
            Assert.That(saved.CallStack.Select(frame => frame.ScenarioAssetGuid), Is.EqualTo(new[] { "root-asset", "child-asset" }));
            if (replaced)
                _database.SetScenarioAssetGuids(new Dictionary<string, string> { ["Root"] = "root-asset", ["Child"] = "another-asset" });

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(replaced ? new[] { "After" } : new[] { "In the child", "After" }));
            if (replaced)
                AssertMoved(restored,
                    ("Root", 1, ScenarioFrameMoveReason.ResumedAfterNestCommand),
                    ("Child", -1, ScenarioFrameMoveReason.ScenarioRemoved));
            else
                Assert.That(restored.MovedFrames, Is.Empty);
        }

        [Test]
        public void RenameMapping_LeavesTheContentIdsOfADerivedDialogueAlone()
        {
            DerivedDialogue line = new DerivedDialogue { SpeakerId = "NAR", DialogueLine = "Hello" };
            ScenarioTextIds.Apply(new List<CommandBase> { line });
            string fingerprint = ScenarioCommandFingerprints.Of(line, _database);

            Assert.That(ScenarioCommandFingerprints.MapScenarioIds(fingerprint, _ => "Renamed"), Is.EqualTo(fingerprint));
            Assert.That(fingerprint, Does.StartWith(nameof(DerivedDialogue) + ":text|~l."));
        }

        [Test]
        public void Fingerprints_KeepScenarioIdsWithASeparatorApart()
        {
            string first = ScenarioCommandFingerprints.Of(NestBranch("A", "B|C"), _database);
            string second = ScenarioCommandFingerprints.Of(NestBranch("A|B", "C"), _database);

            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(ScenarioCommandFingerprints.MapScenarioIds(first, id => id == "B|C" ? "D" : id),
                Is.EqualTo(ScenarioCommandFingerprints.Of(NestBranch("A", "D"), _database)));
        }

        [Test]
        public async Task RestoreOptions_AllowAMissingCharacterStageDuringTheRestoredRun()
        {
            SoScenario root = NewScenario("Root", Line("Saved"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            bool allowedDuringRestore = false;
            _runner.OnDialogueRequested = (_, _, _, _) =>
            {
                allowedDuringRestore = _runner.AllowsMissingCharacterStage;
                return UniTask.CompletedTask;
            };

            ScenarioRunResult restored = await _runner.RestoreStateAsync(saved, new ScenarioRunOptions { AllowMissingCharacterStage = true });

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(allowedDuringRestore, Is.True);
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

        [TestCase("choice replaced", 1, new[] { "Right" }, ScenarioFrameMoveReason.PickedChoiceAskedAgain)]
        [TestCase("option retargeted", 0, new[] { "Left" }, ScenarioFrameMoveReason.PickedOptionRemoved)]
        [TestCase("label edited", 0, new[] { "Left" }, ScenarioFrameMoveReason.CommandChanged)]
        [TestCase("target deleted", 1, new[] { "Right" }, ScenarioFrameMoveReason.PickedChoiceAskedAgain)]
        public async Task CompletedChoice_FollowsTheSavedPickWhileItsScenarioExists(string edit, int expectedChoiceRequests,
            string[] expectedLines, ScenarioFrameMoveReason expectedReason)
        {
            NewScenario("Left", Line("Left"));
            NewScenario("Right", Line("Right"));
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry
            {
                ChoiceId = "GoLeft", Label = "Left", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Left",
                Assignments = Set("Gold+=1").Assignments,
            });
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "GoRight", Label = "Right", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Right" });
            SoScenario root = NewScenario("Root", choice);
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            ScenarioStateCaptureResult capture = null;
            _runner.OnDecisionRecorded += _ => capture = _runner.CaptureStateAsync().GetAwaiter().GetResult();
            await _runner.PlayScenarioAsync(root);
            Assert.That(capture.State.PickedChoiceTargetId, Is.EqualTo("Left"));
            if (edit == "option retargeted") choice.Choices[0].SoScenarioId = "Right";
            if (edit == "choice replaced")
            {
                CommandChoice replacement = new CommandChoice();
                replacement.Choices.Add(new ChoiceEntry { ChoiceId = "Stay", Label = "Stay", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Right" });
                root.Commands[0] = replacement;
            }
            if (edit == "label edited") choice.Choices[0].Label = "Go left";
            if (edit == "target deleted")
            {
                _database.SoScenarios.Remove("Left");
                choice.Choices.RemoveAt(0);
            }
            int choiceRequests = 0;
            _runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequests++;
                return UniTask.FromResult(0);
            };

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(choiceRequests, Is.EqualTo(expectedChoiceRequests));
            Assert.That(_played, Is.EqualTo(expectedLines));
            Assert.That(_runner.Blackboard.GetInt("Gold"), Is.EqualTo(1));
            AssertMoved(restored, ("Root", 0, expectedReason));
        }

        [Test]
        public async Task CaptureStoresTheCommandFingerprintAndThreeNeighborsEachSide()
        {
            SoScenario root = NewScenario("Root", Line("One"), Line("Two"), Line("Three"), Line("Four"), Line("Saved"),
                Line("Six"), Nest("Child"));
            NewScenario("Child", Line("Child"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            ScenarioFrame frame = saved.CallStack.Single();
            Assert.That(frame.CommandFingerprint, Is.EqualTo(ScenarioCommandFingerprints.Of(root.Commands[4], _database)));
            Assert.That(frame.CommandFingerprint, Does.StartWith("CommandTextDialogue:text|~l."));
            Assert.That(frame.FingerprintsBefore, Is.EqualTo(root.Commands.Skip(1).Take(3).Select(command => ScenarioCommandFingerprints.Of(command, _database))));
            Assert.That(frame.FingerprintsAfter, Is.EqualTo(new[]
            {
                ScenarioCommandFingerprints.Of(root.Commands[5], _database), "CommandNestScenario|Child",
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

        private sealed class DerivedDialogue : CommandTextDialogue
        {
        }

        private static CommandNestScenario Nest(string target) => new CommandNestScenario { TargetScenarioId = target };

        private static CommandChoice NestingChoice(string yesTarget, string noTarget)
        {
            CommandChoice choice = new CommandChoice { NestsTarget = true };
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "Yes", Label = "Yes", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = yesTarget });
            choice.Choices.Add(new ChoiceEntry { ChoiceId = "No", Label = "No", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = noTarget });
            return choice;
        }

        private static CommandNestScenarioBranch NestBranch(string ifTrue, string ifFalse) => new CommandNestScenarioBranch
        {
            Condition = new ConditionGroup { Expression = "Gold < 10" },
            ScenarioIdIfTrue = ifTrue,
            ScenarioIdIfFalse = ifFalse,
        };

        private void RenameInDatabase(SoScenario scenario, string newId)
        {
            string oldId = scenario.ScenarioId;
            _database.SoScenarios.Remove(oldId);
            scenario.ScenarioId = newId;
            _database.SoScenarios.Add(newId, scenario);
            _database.RecordRename(oldId, newId);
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
}
