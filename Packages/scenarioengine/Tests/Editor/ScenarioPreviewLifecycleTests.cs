using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using NUnit.Framework;

using UnityEditor;

using UnityEngine;
using UnityEngine.SceneManagement;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioPreviewLifecycleTests
    {
        private readonly List<Object> _created = new List<Object>();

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

        [Test]
        public void PreviewDecisions_KeepDirtyAnswersInMemoryAndSeparateRootProfiles()
        {
            string root = "PreviewDecisionTest-" + Guid.NewGuid().ToString("N");
            string other = root + "-Other";
            ScenarioPreviewDecision saved = new ScenarioPreviewDecision { RootScenarioId = root, ChoiceId = "saved" };
            ScenarioPreviewDecision dirty = new ScenarioPreviewDecision { RootScenarioId = root, ChoiceId = "dirty" };
            try
            {
                ScenarioPreviewSettings.SetDecisions(root, false, new List<ScenarioPreviewDecision> { saved });
                ScenarioPreviewSettings.SetDecisions(root, true, new List<ScenarioPreviewDecision> { dirty });
                Assert.That(ScenarioPreviewSettings.GetDecisions(root, false)[0].ChoiceId, Is.EqualTo("saved"));
                Assert.That(ScenarioPreviewSettings.GetDecisions(root, true)[0].ChoiceId, Is.EqualTo("dirty"));
                Assert.That(ScenarioPreviewSettings.GetDecisions(other, false), Is.Empty);
                ScenarioPreviewSettings.SetDecisions(root, true, new List<ScenarioPreviewDecision>());
                Assert.That(ScenarioPreviewSettings.GetDecisions(root, true), Is.Empty);
                Assert.That(ScenarioPreviewSettings.GetDecisions(root, false), Has.Count.EqualTo(1));
            }
            finally
            {
                ScenarioPreviewSettings.SetDecisions(root, false, new List<ScenarioPreviewDecision>());
                ScenarioPreviewSettings.SetDecisions(root, true, new List<ScenarioPreviewDecision>());
            }
        }

        [Test]
        public void WorkingPreview_RejectsSemanticErrorsAndAcceptsTheCorrectedRevision()
        {
            using TemporaryBlackboardPreset preset = TemporaryBlackboardPreset.WithGoldAndDoorOpen();
            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(ScenarioEngineSettings.instance.ScenarioDatabasePath);
            const string id = "UnsavedPreviewRegression";
            TextScenario invalid = new TextScenario(id, new List<CommandBase>(
                ScenarioTextParser.ParseDocument("@set Gold='rich'", id).Commands));
            Assert.That(ScenarioPreviewSceneGenerator.TryStartPreview(new ScenarioPreviewRequest
            {
                ScenarioId = id,
                StartCommandIndex = 0,
                WorkingScenario = invalid,
                WorkingRevisionHash = "invalid-revision",
            }, out string error), Is.False);
            Assert.That(error, Does.Contain("SCN-VAR-TYPE"));
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            TextScenario cycle = new TextScenario(id, new List<CommandBase> { new CommandNestTextScenario { TargetTextScenarioId = id } });
            Assert.That(ScenarioPreviewSceneGenerator.TryStartPreview(new ScenarioPreviewRequest
            {
                ScenarioId = id,
                StartCommandIndex = 0,
                WorkingScenario = cycle,
                WorkingRevisionHash = "cycle-revision",
            }, out error), Is.False);
            Assert.That(error, Does.Contain("SCN-CYCLE"));
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            TextScenario corrected = new TextScenario(id, new List<CommandBase>(
                ScenarioTextParser.ParseDocument("@set Gold=17", id).Commands));
            Assert.That(ScenarioPreviewSceneGenerator.ValidateWorkingScenario(corrected, database, out error, out _), Is.True, error);
            Assert.That(((CommandSetVariable)corrected.Commands[0]).Assignments[0].Value, Is.EqualTo("17"));

            // A variable only the unsaved edits set still gets the type inferred from those edits.
            TextScenario unsavedVariable = new TextScenario(id, new List<CommandBase>(
                ScenarioTextParser.ParseDocument("@set PreviewOnlyScore=1; PreviewOnlyScore+=0.5", id).Commands));
            Assert.That(ScenarioPreviewSceneGenerator.ValidateWorkingScenario(unsavedVariable, database, out error,
                out List<InferredVariable> inferred), Is.True, error);
            Assert.That(InferredVariable.FindType(inferred, "PreviewOnlyScore"), Is.EqualTo(VariableType.Float));
        }

        [TestCase("@goto {0}")]
        [TestCase("@branch if:\"true\" true:{0} false:{0}")]
        [TestCase("@choice label:Again target:{0}")]
        public void WorkingPreview_AcceptsAScenarioThatGoesBackToItself(string line)
        {
            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(ScenarioEngineSettings.instance.ScenarioDatabasePath);
            const string id = "UnsavedLoop";
            TextScenario loop = new TextScenario(id, new List<CommandBase>(
                ScenarioTextParser.ParseDocument(string.Format(line, id), id).Commands));

            Assert.That(ScenarioPreviewSceneGenerator.ValidateWorkingScenario(loop, database, out string error, out _), Is.True, error);
        }

        [TestCase("goto", false)]
        [TestCase("nest", true)]
        public void WorkingValidation_ReportsACycleThroughASavedScenarioOnlyWithANestEdge(string savedEdgeKind, bool reported)
        {
            ScenarioProjectInputs inputs = new ScenarioProjectInputs();
            inputs.KnownIds.Add("Topic", ScenarioSourceKind.TextScenario);
            List<ScenarioReference> references = new List<ScenarioReference>
            {
                new ScenarioReference { SourceId = "Topic", TargetId = "Hub", EdgeKind = savedEdgeKind },
            };
            ScenarioWorkingBufferValidation validation = ScenarioProjectValidator.ValidateWorkingBuffer("Hub", "Hub.scn",
                new CommandBase[] { new CommandGoToTextScenario { TargetTextScenarioId = "Topic" } }, null, inputs, references);

            Assert.That(validation.HasErrors, Is.EqualTo(reported));
            Assert.That(validation.OverlayGraphDiagnostics.Exists(item => item.Code == "SCN-CYCLE"), Is.EqualTo(reported));
        }

        [Test]
        public void WorkingValidation_IncludesCyclesInReachableDependencies()
        {
            ScenarioProjectInputs inputs = new ScenarioProjectInputs();
            inputs.KnownIds.Add("Child", ScenarioSourceKind.TextScenario);
            List<ScenarioReference> references = new List<ScenarioReference>
            {
                new ScenarioReference { SourceId = "Child", TargetId = "Child", EdgeKind = "nest" }
            };
            ScenarioWorkingBufferValidation validation = ScenarioProjectValidator.ValidateWorkingBuffer("Parent", "Parent.scn",
                new CommandBase[] { new CommandNestTextScenario { TargetTextScenarioId = "Child" } }, null, inputs, references);
            Assert.That(validation.HasErrors, Is.True);
            Assert.That(validation.OverlayGraphDiagnostics.Exists(item => item.Code == "SCN-CYCLE"), Is.True);
        }

        [Test]
        public void RegisterPreviewRunner_BindsTheExactGeneratedRunner()
        {
            ScenarioRunner unrelatedRunner = NewRunner();
            ScenarioRunner previewRunner = NewRunner();
            try
            {
                ScenarioRuntimeTraceBridge.RegisterPreviewRunner(previewRunner);

                Assert.That(ScenarioRuntimeTraceBridge.Runner, Is.SameAs(previewRunner));
                Assert.That(ScenarioRuntimeTraceBridge.Runner, Is.Not.SameAs(unrelatedRunner));
            }
            finally
            {
                ScenarioRuntimeTraceBridge.ClearPreviewRunner(previewRunner);
            }
        }

        [Test]
        public async Task RegisterPreviewRunner_RetainsAChoiceBlockedBeforeTheBridgeAttached()
        {
            ScenarioRunner runner = NewRunner();
            runner.Database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(ScenarioEngineSettings.instance.ScenarioDatabasePath);
            const string id = "EarlyPreviewChoice";
            TextScenario scenario = new TextScenario(id, new List<CommandBase>(ScenarioTextParser.ParseDocument(
                "@choice label:Leave target:sample-end-refuse\n\n@log msg:Unreachable", id).Commands));
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            try
            {
                ScenarioRunResult result = await runner.PlayScenarioAsync(scenario, options);
                Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.PreviewSetupBlocked));
                Assert.That(runner.PendingPreviewChoice, Is.Not.Null);

                ScenarioRuntimeTraceBridge.RegisterPreviewRunner(runner);

                Assert.That(ScenarioRuntimeTraceBridge.PendingChoice, Is.SameAs(runner.PendingPreviewChoice));
                Assert.That(ScenarioRuntimeTraceBridge.PendingChoice.Options, Has.Count.EqualTo(1));
                Assert.That(ScenarioRuntimeTraceBridge.Events.Count, Is.EqualTo(runner.TraceHistory.Count));
            }
            finally
            {
                ScenarioRuntimeTraceBridge.ClearPreviewRunner(runner);
            }
        }

        [Test]
        public void ClearPreviewRunner_PreservesCompletedTraceForInspection()
        {
            ScenarioRunner runner = NewRunner();
            ScenarioTraceEvent traceEvent = new ScenarioTraceEvent { RunId = "preview-run", Sequence = 0 };
            try
            {
                ScenarioRuntimeTraceBridge.RegisterPreviewRunner(runner);
                ScenarioRuntimeTraceBridge.RecordTrace(traceEvent);

                ScenarioRuntimeTraceBridge.ClearPreviewRunner(runner);

                Assert.That(ScenarioRuntimeTraceBridge.Events, Does.Contain(traceEvent));
            }
            finally
            {
                ScenarioRuntimeTraceBridge.ClearPreviewRunner(runner);
            }
        }

        [Test]
        public void AddPreviewRunner_FromAPrefabRecordsTheDatabaseAndPresetAsInstanceOverrides()
        {
            string folderName = "__PreviewRunnerTests-" + Guid.NewGuid().ToString("N");
            string folder = "Assets/" + folderName;
            AssetDatabase.CreateFolder("Assets", folderName);
            try
            {
                GameObject source = new GameObject("Preview Test Runner");
                _created.Add(source);
                source.AddComponent<ScenarioRunner>();
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(source, folder + "/PreviewTestRunner.prefab");
                ScenarioDatabase database = ScriptableObject.CreateInstance<ScenarioDatabase>();
                _created.Add(database);
                ScenarioBlackboardPreset preset = ScriptableObject.CreateInstance<ScenarioBlackboardPreset>();
                _created.Add(preset);
                GameObject host = new GameObject("Preview Test Host");
                _created.Add(host);

                ScenarioRunner runner = ScenarioPreviewSceneGenerator.AddPreviewRunner(prefab, SceneManager.GetActiveScene(),
                    host, database, preset);
                _created.Add(runner.gameObject);

                List<PropertyModification> overrides = new List<PropertyModification>(PrefabUtility.GetPropertyModifications(runner));
                Assert.That(PrefabUtility.IsPartOfPrefabInstance(runner), Is.True);
                Assert.That(overrides.Exists(item => item.propertyPath == "Database" && item.objectReference == database), Is.True);
                Assert.That(overrides.Exists(item => item.propertyPath == "_defaultPreset" && item.objectReference == preset), Is.True);
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        private ScenarioRunner NewRunner()
        {
            GameObject runnerObject = new GameObject("Scenario Runner");
            _created.Add(runnerObject);
            return runnerObject.AddComponent<ScenarioRunner>();
        }

    }
}