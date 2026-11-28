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
    public sealed class NestedChoiceRunTests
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

        [TestCase(true, new[] { "Right", "After choice" })]
        [TestCase(false, new[] { "Right" })]
        public async Task PickedBranch_ComesBackOnlyWhenTheChoiceNests(bool nestsTarget, string[] expected)
        {
            NewScenario("LeftBranch", Record("Left"));
            NewScenario("RightBranch", Record("Right"));
            SoScenario root = NewScenario("Root", Choice(nestsTarget, "LeftBranch", "RightBranch"), Record("After choice"));
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(1);

            ScenarioRunResult result = await _runner.PlayScenarioAsync(root);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_played, Is.EqualTo(expected));
            Assert.That(_runner.DecisionHistory.Single().TargetScenarioId, Is.EqualTo("RightBranch"));
        }

        [Test]
        public async Task StopWhileChoosing_RunsNeitherTheBranchNorTheRest()
        {
            NewScenario("Branch", Record("Branch"));
            SoScenario root = NewScenario("Root", Choice(true, "Branch"), Record("After choice"));
            UniTaskCompletionSource<int> pick = new UniTaskCompletionSource<int>();
            _runner.OnChoiceRequested = (_, ct) => pick.Task.AttachExternalCancellation(ct);

            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            await _runner.StopScenarioAsync();
            pick.TrySetResult(0);

            Assert.That((await active).Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(_played, Is.Empty);
        }

        [Test]
        public async Task SaveInsideTheBranch_RestoresIntoTheBranchAndComesBack()
        {
            NewScenario("Branch", Line("Inside the branch"));
            SoScenario root = NewScenario("Root", Choice(true, "Branch"), Line("After choice"));
            int choiceRequests = 0;
            _runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequests++;
                return UniTask.FromResult(0);
            };
            UniTaskCompletionSource firstLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, line, ct) =>
            {
                _played.Add(line);
                return firstLine.Task.AttachExternalCancellation(ct);
            };
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            Assert.That(capture.State.CallStack.Select(frame => frame.ScenarioId), Is.EqualTo(new[] { "Root", "Branch" }));
            await _runner.StopScenarioAsync();
            await active;
            _played.Clear();

            _runner.OnDialogueRequested = (_, _, line, _) =>
            {
                _played.Add(line);
                return UniTask.CompletedTask;
            };
            ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Inside the branch", "After choice" }));
            Assert.That(choiceRequests, Is.EqualTo(1));
        }

        [Test]
        public async Task SaveAfterTheBranchReturned_RestoresWithoutAskingAgain()
        {
            NewScenario("Branch", Line("Inside the branch"));
            SoScenario root = NewScenario("Root", Choice(true, "Branch"), Line("After choice"));
            int choiceRequests = 0;
            _runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequests++;
                return UniTask.FromResult(0);
            };
            UniTaskCompletionSource afterChoice = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, line, ct) => line == "After choice"
                ? afterChoice.Task.AttachExternalCancellation(ct)
                : UniTask.CompletedTask;
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            Assert.That(capture.State.CallStack.Select(frame => frame.ScenarioId), Is.EqualTo(new[] { "Root" }));
            await _runner.StopScenarioAsync();
            await active;

            _runner.OnDialogueRequested = (_, _, line, _) =>
            {
                _played.Add(line);
                return UniTask.CompletedTask;
            };
            ScenarioRunResult restored = await _runner.RestoreStateAsync(capture.State);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "After choice" }));
            Assert.That(choiceRequests, Is.EqualTo(1));
        }

        [Test]
        public async Task PreviewSetup_PlaysTheStoredBranchAndReachesTheSelectedStep()
        {
            Assert.That(ScenarioTextParser.TryParseAssignments("BranchPlayed=true", out List<VariableAssignment> assignments,
                out string error), Is.True, error);
            NewScenario("Branch", new CommandSetVariable { Assignments = assignments });
            SoScenario root = NewScenario("Root", Choice(true, "Branch"), Record("Selected step"));
            int choiceRequests = 0;
            _runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequests++;
                return UniTask.FromResult(0);
            };
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            ScenarioRunResult first = await _runner.PlayScenarioAsync(root, options);
            Assert.That(first.Status, Is.EqualTo(ScenarioRunStatus.PreviewSetupBlocked));
            ScenarioPreviewChoice question = _runner.PendingPreviewChoice;
            ScenarioPreviewDecision answer = question.Location.Clone();
            answer.ChoiceId = question.Options[0].ChoiceId;
            answer.OptionIndex = question.Options[0].OptionIndex;
            answer.TargetScenarioId = "Branch";
            answer.TargetType = ScenarioTargetType.SoScenario;
            options.PreviewDecisions.Add(answer);

            ScenarioRunResult replayed = await _runner.PlayScenarioAsync(root, options);

            Assert.That(replayed.Status, Is.EqualTo(ScenarioRunStatus.Completed), replayed.Message);
            Assert.That(_runner.Blackboard.GetBool("BranchPlayed"), Is.True);
            Assert.That(_played, Is.EqualTo(new[] { "Selected step" }));
            Assert.That(choiceRequests, Is.Zero);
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

        private CallbackCommand Record(string name) =>
            new CallbackCommand(() => _played.Add(name), ScenarioRestorePolicy.ReplayState);

        private static CommandTextDialogue Line(string text) =>
            new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = text };

        private static CommandChoice Choice(bool nestsTarget, params string[] targets)
        {
            CommandChoice choice = new CommandChoice { NestsTarget = nestsTarget };
            for (int index = 0; index < targets.Length; index++)
            {
                choice.Choices.Add(new ChoiceEntry
                {
                    ChoiceId = "Option" + index,
                    Label = "Option " + index,
                    TargetType = ScenarioTargetType.SoScenario,
                    SoScenarioId = targets[index],
                });
            }

            return choice;
        }
    }
}
