using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
    public sealed class MergedRenameLogRestoreTests
    {
        private readonly List<Object> _created = new List<Object>();
        private readonly List<string> _played = new List<string>();
        private ScenarioRunner _runner;
        private ScenarioDatabase _database;
        private SoScenario _scenarioRenamedByBranchA;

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
            _scenarioRenamedByBranchA = NewScenario("A1", Line("Saved"), Line("Last"));
            NewScenario("B2", Line("Other"));
            _database.RecordRename("B1", "B2");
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
        public async Task MergedLogWithTheSavesRenameFirst_RestoresAndFollowsTheOtherBranchsRename()
        {
            SequencerState saved = await SaveInBranchBAsync();
            RenameScenario(_scenarioRenamedByBranchA, "A2");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.RootScenarioId, Is.EqualTo("A2"));
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public async Task MergedLogWithTheOtherBranchsRenameFirst_RestoresAndFollowsTheOtherBranchsRename()
        {
            SequencerState saved = await SaveInBranchBAsync();
            RenameScenario(_scenarioRenamedByBranchA, "A2");
            WriteLog(("A1", "A2"), ("B1", "B2"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.RootScenarioId, Is.EqualTo("A2"));
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public async Task OtherBranchsRenameMergedFirst_IsFollowedInNestedFramesAndDecisions()
        {
            NewScenario("Root", new CommandNestScenario { TargetScenarioId = "A1" }, Line("Back in root"));
            SequencerState saved = await SaveAtFirstLineAsync("Root");
            saved.DecisionHistory.Add(new ScenarioDecision { ScenarioId = "A1", TargetScenarioId = "A1" });
            RenameScenario(_scenarioRenamedByBranchA, "A2");
            ((CommandNestScenario)_database.SoScenarios["Root"].Commands[0]).TargetScenarioId = "A2";
            WriteLog(("A1", "A2"), ("B1", "B2"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.MovedFrames, Is.Empty);
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last", "Back in root" }));
            ScenarioDecision decision = _runner.DecisionHistory.Single();
            Assert.That((decision.ScenarioId, decision.TargetScenarioId), Is.EqualTo(("A2", "A2")));
        }

        [Test]
        public async Task SaveWithARenameMissingFromTheLog_IsRejectedByNameAndTheRunContinues()
        {
            SequencerState saved = await SaveInBranchBAsync();
            WriteLog(("A1", "A2"), ("B1", "Elsewhere"));
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(_database.SoScenarios["B2"]).AsTask();
            string runId = _runner.RunId;

            ScenarioRunResult rejected = await _runner.RestoreStateAsync(saved);

            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(rejected.Message, Does.Contain("'B1' to 'B2'"));
            Assert.That(rejected.Message, Does.Contain("newer scenario database or with another branch's database"));
            Assert.That((_runner.IsRunning, _runner.RunId), Is.EqualTo((true, runId)));
            advance.TrySetResult();
            Assert.That((await active).Status, Is.EqualTo(ScenarioRunStatus.Completed));
        }

        [Test]
        public async Task SaveThatSawTheSameRenameTwice_NeedsBothEntriesInTheLog()
        {
            WriteLog(("B1", "B2"), ("B2", "B1"), ("B1", "B2"));
            SequencerState saved = await SaveInBranchBAsync();

            WriteLog(("B2", "B1"), ("X1", "X2"), ("B1", "B2"), ("B1", "B2"));
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);
            WriteLog(("X1", "X2"), ("B1", "B2"), ("B2", "B1"));
            LogAssert.Expect(LogType.Error, new Regex("'B1' to 'B2'"));
            ScenarioRunResult rejected = await _runner.RestoreStateAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
        }

        [TestCase("before both renames")]
        [TestCase("branch with the kept ID")]
        [TestCase("branch with the other ID")]
        public async Task ScenarioRenamedInBothBranches_RestoresEverySaveWithTheLogFromTheReadme(string savedIn)
        {
            SoScenario intro = NewScenario("Intro", Line("Saved"), Line("Last"));
            WriteLog();
            if (savedIn == "branch with the kept ID") RenameScenario(intro, "Opening");
            else if (savedIn == "branch with the other ID") RenameScenario(intro, "Prologue");
            SequencerState saved = await SaveAtFirstLineAsync(intro.ScenarioId);
            if (intro.ScenarioId != "Opening") RenameScenario(intro, "Opening");
            WriteLog(("Intro", "Prologue"), ("Prologue", "Intro"), ("Intro", "Opening"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.RootScenarioId, Is.EqualTo("Opening"));
            Assert.That(restored.MovedFrames, Is.Empty);
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public async Task SameIdCreatedInBothBranches_CountsTheScenarioThatKeepsItAsRemovedInItsBranchsSaves()
        {
            NewScenario("Harbor", Line("Kept harbor"));
            _database.SetScenarioAssetGuids(new Dictionary<string, string> { ["Harbor"] = "kept-asset" });
            SequencerState saved = await SaveAtFirstLineAsync("Harbor");
            NewScenario("Dock", Line("Other branch's harbor"));
            _database.SetScenarioAssetGuids(new Dictionary<string, string> { ["Harbor"] = "kept-asset", ["Dock"] = "other-asset" });
            _database.RecordRename("Harbor", "Dock");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.StartOver), restored.Message);
            Assert.That(_played, Is.Empty);
        }

        [Test]
        public async Task CaptureRightAfterARestore_RecordsEveryEntryOfTheLogAsSeen()
        {
            SequencerState saved = await SaveInBranchBAsync();
            RenameScenario(_scenarioRenamedByBranchA, "A2");
            WriteLog(("A1", "A2"), ("B1", "B2"));
            UniTaskCompletionSource advance = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => advance.Task.AttachExternalCancellation(ct);

            Task<ScenarioRunResult> restored = _runner.RestoreStateAsync(saved).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            await _runner.StopScenarioAsync();
            await restored;

            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            Assert.That(capture.State.SeenRenames.Select(rename => (rename.OldId, rename.NewId)),
                Is.EqualTo(new[] { ("A1", "A2"), ("B1", "B2") }));
            Assert.That(saved.SeenRenames.Select(rename => rename.OldId), Is.EqualTo(new[] { "B1" }));
        }

        [TestCase(null, null)]
        [TestCase("", "B3")]
        [TestCase("B3", "")]
        [TestCase("", "")]
        [TestCase("B3", "B3")]
        public async Task HandEditedLogEntry_DoesNotStopCaptureOrRestore(string oldId, string newId)
        {
            RenamedScenario edited = oldId == null && newId == null ? null : new RenamedScenario { OldId = oldId, NewId = newId };
            SequencerState savedBeforeTheEdit = await SaveInBranchBAsync();
            ((List<RenamedScenario>)_database.RenamedScenarios).Add(edited);
            SequencerState savedAfterTheEdit = await SaveInBranchBAsync();

            foreach (SequencerState saved in new[] { savedBeforeTheEdit, savedAfterTheEdit })
            {
                Assert.That(SequencerState.TryReadJson(saved.ToJson(), out SequencerState read, out string error), Is.True, error);
                _played.Clear();
                ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(read);
                Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
                Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
            }
        }

        [TestCase("", "A1", ScenarioRunStatus.StartOver)]
        [TestCase("A1", "A1", ScenarioRunStatus.StartOver)]
        [TestCase("A1", "", ScenarioRunStatus.Failed)]
        public async Task HandEditedLogEntryOfTheSavedScenario_EndsTheRestoreWithAResult(string oldId, string newId,
            ScenarioRunStatus expected)
        {
            SequencerState saved = await SaveInBranchBAsync();
            WriteLog(("B1", "B2"), (oldId, newId));
            if (expected == ScenarioRunStatus.Failed) LogAssert.Expect(LogType.Error, new Regex("has no scenario ID"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(expected), restored.Message);
            Assert.That(_played, Is.Empty);
        }

        private Task<SequencerState> SaveInBranchBAsync() => SaveAtFirstLineAsync("A1");

        private async Task<SequencerState> SaveAtFirstLineAsync(string rootId)
        {
            UniTaskCompletionSource waitAtSavedLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => waitAtSavedLine.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(_database.SoScenarios[rootId]).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await active;
            return capture.State;
        }

        private void RenameScenario(SoScenario scenario, string newId)
        {
            _database.RecordRename(scenario.ScenarioId, newId);
            _database.RenameCatalogEntry(scenario.ScenarioId, newId);
            scenario.ScenarioId = newId;
        }

        private void WriteLog(params (string OldId, string NewId)[] renames)
        {
            List<RenamedScenario> log = (List<RenamedScenario>)_database.RenamedScenarios;
            log.Clear();
            log.AddRange(renames.Select(rename => new RenamedScenario { OldId = rename.OldId, NewId = rename.NewId }));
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
    }
}
