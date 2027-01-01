using System.Collections.Generic;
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
            RenameBranchAScenario();
            _database.RecordRename("A1", "A2");

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.RootScenarioId, Is.EqualTo("A2"));
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public async Task MergedLogWithTheOtherBranchsRenameFirst_RejectsTheSaveForItsRenameHistory()
        {
            SequencerState saved = await SaveInBranchBAsync();
            RenameBranchAScenario();
            ((List<RenamedScenario>)_database.RenamedScenarios).Insert(0, new RenamedScenario { OldId = "A1", NewId = "A2" });
            LogAssert.Expect(LogType.Error, new Regex("rename history differs from this one"));

            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That((restored.Status, restored.Message), Is.EqualTo((ScenarioRunStatus.Failed,
                "Save state was made with a scenario database whose rename history differs from this one.")));
        }

        private async Task<SequencerState> SaveInBranchBAsync()
        {
            UniTaskCompletionSource waitAtSavedLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => waitAtSavedLine.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(_scenarioRenamedByBranchA).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await active;
            return capture.State;
        }

        private void RenameBranchAScenario()
        {
            _database.RenameCatalogEntry("A1", "A2");
            _scenarioRenamedByBranchA.ScenarioId = "A2";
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
