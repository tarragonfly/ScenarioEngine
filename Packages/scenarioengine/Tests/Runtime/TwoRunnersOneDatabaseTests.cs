using System;
using System.Collections.Generic;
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
    public sealed class TwoRunnersOneDatabaseTests
    {
        private readonly List<Object> _created = new List<Object>();
        private ScenarioDatabase _database;
        private ScenarioRunner _mainRunner;
        private ScenarioRunner _barkRunner;

        [SetUp]
        public void SetUp()
        {
            _database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(_database);
            _database.Characters = TestCharacterCasts.With(new CharacterRecord("NAR", "NAR"));
            _created.Add(_database.Characters);
            _mainRunner = AddRunner("Main Runner");
            _barkRunner = AddRunner("Bark Runner");
        }

        [TearDown]
        public void TearDown()
        {
            LogAssert.ignoreFailingMessages = false;
            for (int index = _created.Count - 1; index >= 0; index--)
            {
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            }

            _created.Clear();
        }

        [Test]
        public async Task SecondRunnerOnTheSameTextScenario_FailsWithTheFirstRunnersCommandError()
        {
            TextScenario bark = AddText("Bark", "NAR: Listen\n@branch if:\"Broken > 0\" true:Missing false:Done");
            AddText("Done", "@log msg:Done");
            _mainRunner.OnScenarioStart += _ => _mainRunner.Blackboard.SetInt("Broken", 1);
            _barkRunner.OnScenarioStart += _ => _barkRunner.Blackboard.SetInt("Broken", 0);
            UniTaskCompletionSource mainLine = WaitAtDialogueLines(_mainRunner);
            UniTaskCompletionSource barkLine = WaitAtDialogueLines(_barkRunner);
            LogAssert.ignoreFailingMessages = true;

            Task<ScenarioRunResult> mainRun = _mainRunner.PlayScenarioAsync(bark).AsTask();
            Task<ScenarioRunResult> barkRun = _barkRunner.PlayScenarioAsync(bark).AsTask();
            mainLine.TrySetResult();
            ScenarioRunResult mainResult = await mainRun;
            barkLine.TrySetResult();
            ScenarioRunResult barkResult = await barkRun;

            Assert.That(mainResult.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(mainResult.Message, Does.Contain("target scenario 'Missing' was not found"));
            Assert.That(_barkRunner.Blackboard.GetInt("Broken"), Is.EqualTo(0));
            Assert.That(barkResult.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(barkResult.Message, Is.EqualTo(mainResult.Message));
        }

        [Test]
        public async Task SecondRunnerOnTheSameAssetScenario_ReplacesTheServiceTheFirstRunnersCommandHolds()
        {
            SoundPlayer mainPlayer = new SoundPlayer();
            SoundPlayer barkPlayer = new SoundPlayer();
            _mainRunner.SetCommandPreparer(new SoundPlayerPreparer { Player = mainPlayer });
            _barkRunner.SetCommandPreparer(new SoundPlayerPreparer { Player = barkPlayer });
            SoScenario jingle = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(jingle);
            jingle.ScenarioId = "Jingle";
            jingle.Commands.Add(new PlaySoundCommand());
            _database.SoScenarios.Add("Jingle", jingle);

            Task<ScenarioRunResult> mainRun = _mainRunner.PlayScenarioAsync(jingle).AsTask();
            Task<ScenarioRunResult> barkRun = _barkRunner.PlayScenarioAsync(jingle).AsTask();
            mainPlayer.ClipLoaded.TrySetResult();
            barkPlayer.ClipLoaded.TrySetResult();
            ScenarioRunResult mainResult = await mainRun;
            ScenarioRunResult barkResult = await barkRun;

            Assert.That(mainResult.Status, Is.EqualTo(ScenarioRunStatus.Completed), mainResult.Message);
            Assert.That(barkResult.Status, Is.EqualTo(ScenarioRunStatus.Completed), barkResult.Message);
            Assert.That((mainPlayer.PlayedClips, barkPlayer.PlayedClips), Is.EqualTo((0, 2)));
        }

        private ScenarioRunner AddRunner(string name)
        {
            GameObject runnerObject = new GameObject(name);
            _created.Add(runnerObject);
            ScenarioRunner runner = runnerObject.AddComponent<ScenarioRunner>();
            runner.Database = _database;
            return runner;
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

        private static UniTaskCompletionSource WaitAtDialogueLines(ScenarioRunner runner)
        {
            UniTaskCompletionSource line = new UniTaskCompletionSource();
            runner.OnDialogueRequested = (_, _, _, ct) => line.Task.AttachExternalCancellation(ct);
            return line;
        }

        private sealed class SoundPlayer
        {
            public readonly UniTaskCompletionSource ClipLoaded = new UniTaskCompletionSource();
            public int PlayedClips;
        }

        private sealed class SoundPlayerPreparer : ICommandPreparer
        {
            public SoundPlayer Player;

            public void PrepareCommand(CommandBase command)
            {
                if (command is PlaySoundCommand playSound) playSound.Player = Player;
            }
        }

        private sealed class PlaySoundCommand : CommandBase
        {
            [NonSerialized] public SoundPlayer Player;

            public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
            {
                await Player.ClipLoaded.Task.AttachExternalCancellation(ct);
                Player.PlayedClips++;
            }
        }
    }
}
