using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;
using UnityEngine.TestTools;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioStarterTests
    {
        private const string EntryId = "StarterTestEntry";
        private const string OverrideId = "StarterTestOverride";

        private readonly List<Object> _created = new List<Object>();
        private readonly List<string> _playedScenarioIds = new List<string>();
        private bool _debugOverrideWasEnabled;
        private string _debugOverrideScenarioId;
        private ScenarioRunner _runner;
        private ScenarioDatabase _database;
        private ScenarioStarter _starter;

        [SetUp]
        public void SetUp()
        {
            _debugOverrideWasEnabled = ScenarioDebugSettings.IsEnabled;
            _debugOverrideScenarioId = ScenarioDebugSettings.EntryScenarioId;
            ScenarioDebugSettings.IsEnabled = false;

            GameObject runnerObject = Track(new GameObject("Scenario Runner"));
            _runner = runnerObject.AddComponent<ScenarioRunner>();
            _runner.OnDialogueRequested = (_, _, _, _) => UniTask.CompletedTask;
            _runner.OnScenarioStart += _playedScenarioIds.Add;
            _database = Track(ScriptableObject.CreateInstance<ScenarioDatabase>());
            _runner.Database = _database;

            _starter = Track(new GameObject("Scenario Starter")).AddComponent<ScenarioStarter>();
            using SerializedObject serialized = new SerializedObject(_starter);
            serialized.FindProperty("_entryScenario").objectReferenceValue = NewScenarioInDatabase(EntryId);
            serialized.FindProperty("_runner").objectReferenceValue = _runner;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        [TearDown]
        public void TearDown()
        {
            ScenarioDebugSettings.IsEnabled = _debugOverrideWasEnabled;
            ScenarioDebugSettings.EntryScenarioId = _debugOverrideScenarioId;
            for (int index = _created.Count - 1; index >= 0; index--)
            {
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            }

            _created.Clear();
            _playedScenarioIds.Clear();
        }

        [Test]
        public async Task PlayEntryScenario_PlaysTheEntryScenario()
        {
            ScenarioRunResult result = await _starter.PlayEntryScenarioAsync();

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_playedScenarioIds, Is.EqualTo(new[] { EntryId }));
        }

        [Test]
        public async Task PlayEntryScenario_PlaysTheDebugOverrideScenarioInstead()
        {
            NewScenarioInDatabase(OverrideId);
            ScenarioDebugSettings.IsEnabled = true;
            ScenarioDebugSettings.EntryScenarioId = OverrideId;

            ScenarioRunResult result = await _starter.PlayEntryScenarioAsync();

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(_playedScenarioIds, Is.EqualTo(new[] { OverrideId }));
        }

        [Test]
        public async Task PlayEntryScenario_PlaysTheEntryScenarioWhenTheDebugOverrideIsNotInTheDatabase()
        {
            ScenarioDebugSettings.IsEnabled = true;
            ScenarioDebugSettings.EntryScenarioId = OverrideId;
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape($"Scenario ID '{OverrideId}' not found in the database")));

            await _starter.PlayEntryScenarioAsync();

            Assert.That(_playedScenarioIds, Is.EqualTo(new[] { EntryId }));
        }

        [Test]
        public async Task PlayEntryScenario_IgnoresTheDebugOverrideScenarioWhileTheOverrideIsOff()
        {
            NewScenarioInDatabase(OverrideId);
            ScenarioDebugSettings.EntryScenarioId = OverrideId;

            await _starter.PlayEntryScenarioAsync();

            Assert.That(_playedScenarioIds, Is.EqualTo(new[] { EntryId }));
        }

        private SoScenario NewScenarioInDatabase(string id)
        {
            SoScenario scenario = Track(ScriptableObject.CreateInstance<SoScenario>());
            scenario.ScenarioId = id;
            scenario.Commands.Add(new CallbackCommand(() => { }));
            _database.SoScenarios.Add(id, scenario);
            return scenario;
        }

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}