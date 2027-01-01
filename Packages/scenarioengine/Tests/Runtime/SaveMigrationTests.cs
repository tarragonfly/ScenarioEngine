using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;
using UnityEngine.TestTools;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace ScenarioEngine.Tests
{
    public sealed class SaveMigrationTests
    {
        private const string SampleDatabaseIdentity = "save-sample-database";
        private static string SampleSaveFolder =>
            Path.Combine(PackageInfo.FindForAssembly(typeof(ScenarioRunner).Assembly).resolvedPath, "Tests", "Runtime", "SaveSamples");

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
            _runner.GameVersion = "1.0";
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
        public void ReleaseVersions_CompareNumberByNumber()
        {
            Assert.That(Parse("1.10") > Parse("1.9"), Is.True);
            Assert.That(Parse("1.2").CompareTo(Parse("1.2.0")), Is.Zero);
            Assert.That(Parse("2") > Parse("1.99.99"), Is.True);
            Assert.That(ReleaseVersion.TryParse("1.x", out _), Is.False);
            Assert.That(ReleaseVersion.TryParse("1..2", out _), Is.False);
            Assert.That(ReleaseVersion.TryParse("", out _), Is.False);
        }

        [Test]
        public void EngineReleaseVersion_MatchesThePackageVersion()
        {
            PackageInfo package = PackageInfo.FindForAssembly(typeof(ScenarioRunner).Assembly);

            Assert.That(package.version, Is.EqualTo(ScenarioEngineRelease.Version));
        }

        [Test]
        public async Task SaveWrittenAsJson_ReadsBackAndResumesAtTheSavedLine()
        {
            SoScenario root = NewScenario("Root", Line("First"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            Assert.That(SequencerState.TryReadJson(saved.ToJson(), out SequencerState read, out string error), Is.True, error);
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(read);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public async Task SaveFromNewerCompatibleEngine_LoadsAndIgnoresItsNewFields()
        {
            SoScenario root = NewScenario("Root", Line("First"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            JObject json = JObject.Parse(saved.ToJson());
            json[nameof(SequencerState.EngineVersion)] = "99.0";
            json[nameof(SequencerState.OldestEngineVersionThatLoads)] = "0.1";
            json["FieldFromALaterRelease"] = new JObject { ["Value"] = 3 };

            Assert.That(SequencerState.TryReadJson(json.ToString(), out SequencerState read, out string error), Is.True, error);
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(read);

            Assert.That(read.EngineVersion, Is.EqualTo(ScenarioEngineRelease.Version));
            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public void SaveFromNewerEngineAfterABreakingChange_IsRejectedWithTheVersionItNeeds()
        {
            JObject json = new JObject
            {
                [nameof(SequencerState.EngineVersion)] = "99.0",
                [nameof(SequencerState.OldestEngineVersionThatLoads)] = "98.1",
            };

            Assert.That(SequencerState.TryReadJson(json.ToString(), out SequencerState read, out string error), Is.False);
            Assert.That(read, Is.Null);
            Assert.That(error, Does.Contain("needs Scenario Engine 98.1 or later"));
        }

        [Test]
        public void SaveWithoutAnEngineVersion_IsRejected()
        {
            Assert.That(SequencerState.TryReadJson("{\"Version\":9}", out _, out string error), Is.False);
            Assert.That(error, Does.Contain("before Scenario Engine wrote its release version"));
            Assert.That(SequencerState.TryReadJson("not json", out _, out string parseError), Is.False);
            Assert.That(parseError, Does.Contain("can't be read"));
        }

        [Test]
        public void OlderSave_RunsTheEngineUpgradesAfterItsReleaseInOrder()
        {
            List<string> ran = new List<string>();
            List<SaveFormatUpgrade> upgrades = new List<SaveFormatUpgrade>
            {
                new SaveFormatUpgrade("0.5.0", true, _ => ran.Add("0.5.0")),
                new SaveFormatUpgrade("0.4.0", true, save =>
                {
                    ran.Add("0.4.0");
                    save[nameof(SequencerState.GameVersion)] = (string)save["GameRelease"] + ".1";
                }),
                new SaveFormatUpgrade("0.2.0", false, _ => ran.Add("0.2.0")),
                new SaveFormatUpgrade("0.3.0", false, save =>
                {
                    ran.Add("0.3.0");
                    save["GameRelease"] = save["OldGameRelease"];
                }),
            };
            JObject json = new JObject
            {
                [nameof(SequencerState.EngineVersion)] = "0.2.0",
                ["OldGameRelease"] = "1.4",
            };

            bool read = SaveFormatUpgrades.TryRead(json.ToString(), "0.4.0", upgrades, out SequencerState state, out string error);

            Assert.That(read, Is.True, error);
            Assert.That(ran, Is.EqualTo(new[] { "0.3.0", "0.4.0" }));
            Assert.That(state.GameVersion, Is.EqualTo("1.4.1"));
            Assert.That(state.EngineVersion, Is.EqualTo("0.4.0"));
            Assert.That(SaveFormatUpgrades.FindOldestEngineVersionThatLoads("0.4.0", upgrades), Is.EqualTo("0.3.0"));
            Assert.That(SaveFormatUpgrades.FindOldestEngineVersionThatLoads("0.2.5", upgrades), Is.EqualTo("0.2.0"));
            Assert.That(SaveFormatUpgrades.FindOldestEngineVersionThatLoads("0.1.0", upgrades), Is.Null);
        }

        [Test]
        public async Task OlderGameSave_RunsTheMigrationStepsAfterItsVersionInOrder()
        {
            _database.InferredVariables.Add(new InferredVariable { Key = "Coins", Type = VariableType.Int });
            List<string> ran = new List<string>();
            SoScenario root = NewScenario("Root", Set("Gold = 5"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            _runner.GameVersion = "1.2";
            _runner.AddSaveMigration("1.2", false, save =>
            {
                ran.Add($"1.2 from {save.SavedGameVersion}");
                save.Blackboard.SetInt("Coins", save.Blackboard.GetInt("Coins") * 10);
            });
            _runner.AddSaveMigration("1.1", true, save =>
            {
                ran.Add("1.1");
                save.RenameVariable("Gold", "Coins");
            });
            _runner.AddSaveMigration("1.0", false, _ => ran.Add("1.0"));
            _runner.AddSaveMigration("1.3", false, _ => ran.Add("1.3"));
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(ran, Is.EqualTo(new[] { "1.1", "1.2 from 1.0" }));
            Assert.That(_runner.Blackboard.GetInt("Coins"), Is.EqualTo(50));
            Assert.That(_runner.Blackboard.Has("Gold"), Is.False);
            Assert.That(restored.DiscardedVariables, Is.Empty);
        }

        [Test]
        public async Task SaveCapturedAfterMigrations_RecordsTheNewestBreakingStepAsOldestVersion()
        {
            _runner.GameVersion = "2.4";
            _runner.AddSaveMigration("1.5", false, _ => { });
            _runner.AddSaveMigration("2.1", false, _ => { });
            _runner.AddSaveMigration("2.3", true, _ => { });
            _runner.AddSaveMigration("3.0", false, _ => { });
            SoScenario root = NewScenario("Root", Line("Saved"));

            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            Assert.That(saved.GameVersion, Is.EqualTo("2.4"));
            Assert.That(saved.OldestGameVersionThatLoads, Is.EqualTo("2.1"));
            Assert.That(saved.EngineVersion, Is.EqualTo(ScenarioEngineRelease.Version));
        }

        [Test]
        public async Task MappedScenarioId_ResumesTheSavedLineInTheScenarioThatReplacedIt()
        {
            SoScenario side = NewScenario("SideQuest", Line("First"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(side, "Saved");
            _database.SoScenarios.Remove("SideQuest");
            NewScenario("MainQuest", Line("Opening"), Line("First"), Line("Saved"), Line("Last"));

            _runner.GameVersion = "1.1";
            _runner.AddSaveMigration("1.1", true, save => save.MapScenarioId("SideQuest", "MainQuest"));
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.RootScenarioId, Is.EqualTo("MainQuest"));
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public async Task NewerGameSave_KeepsVariablesThisVersionDoesNotKnowAndNeverLowersTheVersion()
        {
            _database.InferredVariables.Add(new InferredVariable { Key = "Reputation", Type = VariableType.Int });
            _runner.GameVersion = "1.3";
            _runner.AddSaveMigration("1.1", false, _ => { });
            _runner.AddSaveMigration("1.2", true, _ => { });
            SoScenario root = NewScenario("Root", Set("Gold = 5; Reputation = 2"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            ScenarioRunner olderGame = NewOlderGameRunner("1.2");
            _database.InferredVariables.RemoveAll(variable => variable.Key == "Reputation");
            UniTaskCompletionSource waitAtSavedLine = new UniTaskCompletionSource();
            olderGame.OnDialogueRequested = (_, _, _, ct) => waitAtSavedLine.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> restored = olderGame.RestoreStateAsync(saved).AsTask();
            ScenarioStateCaptureResult resaved = await olderGame.CaptureStateAsync();
            waitAtSavedLine.TrySetResult();
            ScenarioRunResult result = await restored;

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(result.DiscardedVariables, Is.Empty);
            Assert.That(olderGame.Blackboard.GetInt("Reputation"), Is.EqualTo(2));
            Assert.That(resaved.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), resaved.Message);
            Assert.That(resaved.State.GameVersion, Is.EqualTo("1.3"));
            Assert.That(resaved.State.OldestGameVersionThatLoads, Is.EqualTo("1.1"));
            Assert.That(resaved.State.BlackboardJson, Does.Contain("Reputation"));
        }

        [Test]
        public async Task SaveJson_IgnoresTheGamesGlobalNewtonsoftSettings()
        {
            SoScenario root = NewScenario("Root", Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            Func<JsonSerializerSettings> previousSettings = JsonConvert.DefaultSettings;
            JsonConvert.DefaultSettings = () => new JsonSerializerSettings
            {
                ContractResolver = new CamelCasePropertyNamesContractResolver(),
                MissingMemberHandling = MissingMemberHandling.Error,
            };
            try
            {
                string json = saved.ToJson();
                JObject withLaterField = JObject.Parse(json);
                withLaterField["FieldFromALaterRelease"] = 1;

                Assert.That(json, Does.Contain("\"EngineVersion\""));
                Assert.That(SequencerState.TryReadJson(withLaterField.ToString(), out SequencerState read, out string error), Is.True, error);
                Assert.That(read.CallStack[0].CommandFingerprint, Is.EqualTo(saved.CallStack[0].CommandFingerprint));
            }
            finally
            {
                JsonConvert.DefaultSettings = previousSettings;
            }
        }

        [Test]
        public async Task MappedScenarioId_StillResumesWhenALaterRenameCreatedTheNewId()
        {
            SoScenario side = NewScenario("SideQuest", Line("First"), Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(side, "Saved");
            _database.SoScenarios.Remove("SideQuest");
            NewScenario("MainQuest", Line("First"), Line("Saved"), Line("Last"));
            _database.RecordRename("Draft", "MainQuest");

            _runner.GameVersion = "1.1";
            _runner.AddSaveMigration("1.1", true, save => save.MapScenarioId("SideQuest", "MainQuest"));
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.RootScenarioId, Is.EqualTo("MainQuest"));
            Assert.That(_played, Is.EqualTo(new[] { "Saved", "Last" }));
        }

        [Test]
        public async Task ScenarioMappedOntoItsCaller_ResumesTheCallerAfterItsNestCommand()
        {
            NewScenario("Chapter1", Line("Before"), new CommandNestScenario { TargetScenarioId = "SideQuest" }, Line("After"));
            NewScenario("SideQuest", Line("Side saved"), Line("Side last"));
            SequencerState saved = await SaveAtLineAsync(_database.SoScenarios["Chapter1"], "Side saved");
            _database.SoScenarios.Remove("SideQuest");

            _runner.GameVersion = "1.1";
            _runner.AddSaveMigration("1.1", true, save => save.MapScenarioId("SideQuest", "Chapter1"));
            ScenarioRunResult restored = await RestoreAndPlayEveryLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_played, Is.EqualTo(new[] { "After" }));
        }

        [Test]
        public async Task ClearedBlackboardAfterANewerSave_SavesWithThisGamesVersion()
        {
            _runner.GameVersion = "1.3";
            SoScenario root = NewScenario("Root", Line("Saved"), Line("Last"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            ScenarioRunner olderGame = NewOlderGameRunner("1.2");
            olderGame.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            Assert.That((await olderGame.RestoreStateAsync(saved)).Status, Is.EqualTo(ScenarioRunStatus.Completed));

            olderGame.Blackboard.Clear();
            UniTaskCompletionSource waitAtSavedLine = new UniTaskCompletionSource();
            olderGame.OnDialogueRequested = (_, _, _, ct) => waitAtSavedLine.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> newGame = olderGame.PlayScenarioAsync(root).AsTask();
            ScenarioStateCaptureResult newGameSave = await olderGame.CaptureStateAsync();
            waitAtSavedLine.TrySetResult();
            await newGame;

            Assert.That(newGameSave.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), newGameSave.Message);
            Assert.That(newGameSave.State.GameVersion, Is.EqualTo("1.2"));
        }

        [Test]
        public async Task NewerGameSaveAfterABreakingStep_IsRejectedWithTheVersionItNeeds()
        {
            _runner.GameVersion = "1.3";
            _runner.AddSaveMigration("1.3", false, _ => { });
            SoScenario root = NewScenario("Root", Line("Saved"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            ScenarioRunner olderGame = NewOlderGameRunner("1.2.5");
            LogAssert.Expect(LogType.Error, new Regex("needs game version 1.3 or later"));
            ScenarioRunResult rejected = await olderGame.RestoreStateAsync(saved);

            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(rejected.Message, Does.Contain("This is version 1.2.5"));
        }

        [Test]
        public async Task SaveMigrationThatThrows_FailsTheRestoreWithItsVersion()
        {
            SoScenario root = NewScenario("Root", Line("Saved"));
            SequencerState saved = await SaveAtLineAsync(root, "Saved");
            _runner.GameVersion = "1.1";
            _runner.AddSaveMigration("1.1", true, _ => throw new InvalidOperationException("Fix"));
            LogAssert.Expect(LogType.Error, new Regex("migration to game version 1.1 failed"));

            ScenarioRunResult rejected = await _runner.RestoreStateAsync(saved);

            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
        }

        [Test]
        public async Task GameVersionThatIsNotARelease_CantBeSaved()
        {
            _runner.GameVersion = "beta";
            SoScenario root = NewScenario("Root", Line("Saved"));
            UniTaskCompletionSource waitAtSavedLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, _, ct) => waitAtSavedLine.Task.AttachExternalCancellation(ct);
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();

            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            waitAtSavedLine.TrySetResult();
            await active;

            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.NotSaveableNow));
            Assert.That(capture.Message, Does.Contain("'beta' isn't a release version"));
        }

        [Test]
        public void SaveMigrationsForTheSameVersion_AreRefused()
        {
            _runner.AddSaveMigration("1.2", true, _ => { });

            Assert.Throws<ArgumentException>(() => _runner.AddSaveMigration("1.2.0", false, _ => { }));
            Assert.Throws<ArgumentException>(() => _runner.AddSaveMigration("next", false, _ => { }));
        }

        [TestCase("0.2.0")]
        [TestCase("0.5.0")]
        public async Task SampleSaveWithoutSeenRenames_IsReadButRejectedByRestore(string engineVersion)
        {
            string json = File.ReadAllText(Path.Combine(SampleSaveFolder, $"save-engine-{engineVersion}.json"));
            AddSampleScenario();
            _database.RecordRename("Crossing", "Ferry");
            LogAssert.Expect(LogType.Error, new Regex("no record of the scenario renames it has seen"));

            Assert.That(SequencerState.TryReadJson(json, out SequencerState read, out string error), Is.True, error);
            ScenarioRunResult rejected = await RestoreAndPlayEveryLineAsync(read);

            Assert.That(rejected.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(rejected.Message, Does.Contain("made by Scenario Engine 0.5.0 or earlier"));
            Assert.That(_played, Is.Empty);
        }

        [Test]
        public async Task SaveWith100SeenRenames_IsAtMost12000CharactersLongerThanWithNone()
        {
            SoScenario root = NewScenario("Root", Line("Saved"));
            int lengthWithEmptyLog = (await SaveAtLineAsync(root, "Saved")).ToJson().Length;
            for (int index = 0; index < 100; index++)
                _database.RecordRename($"ScenarioOldName{index:D5}", $"ScenarioNewName{index:D5}");

            SequencerState saved = await SaveAtLineAsync(root, "Saved");

            int length = saved.ToJson().Length;
            TestContext.WriteLine($"Save length with an empty log: {lengthWithEmptyLog}, with 100 entries: {length}");
            Assert.That(saved.SeenRenames, Has.Count.EqualTo(100));
            Assert.That(saved.SeenRenames[0].OldId, Has.Length.EqualTo(20));
            Assert.That(length - lengthWithEmptyLog, Is.LessThanOrEqualTo(12000));
        }

        private SoScenario AddSampleScenario()
        {
            SetSerializedField(_database, "_databaseIdentity", SampleDatabaseIdentity);
            return NewScenario("Ferry", Line("Morning."), Set("Gold = 12"), Line("The bridge is out."), Line("We take the ferry."));
        }

        private async Task<SequencerState> SaveAtLineAsync(SoScenario root, string line)
        {
            UniTaskCompletionSource waitAtSavedLine = new UniTaskCompletionSource();
            _runner.OnDialogueRequested = (_, _, shownLine, ct) =>
                shownLine == line ? waitAtSavedLine.Task.AttachExternalCancellation(ct) : UniTask.CompletedTask;
            Task<ScenarioRunResult> active = _runner.PlayScenarioAsync(root).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await active;
            return capture.State;
        }

        private ScenarioRunner NewOlderGameRunner(string gameVersion)
        {
            GameObject runnerObject = new GameObject("Older Game Runner");
            _created.Add(runnerObject);
            ScenarioRunner runner = runnerObject.AddComponent<ScenarioRunner>();
            runner.Database = _database;
            runner.SetCommandPreparer(new EmptyCommandPreparer());
            runner.GameVersion = gameVersion;
            return runner;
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

        private static void SetSerializedField(Object target, string field, object value)
        {
            using SerializedObject serialized = new SerializedObject(target);
            SerializedProperty property = serialized.FindProperty(field);
            Assert.That(property, Is.Not.Null, $"{target.GetType().Name} has no serialized field '{field}'");
            property.boxedValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static ReleaseVersion Parse(string text)
        {
            Assert.That(ReleaseVersion.TryParse(text, out ReleaseVersion version), Is.True, text);
            return version;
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
