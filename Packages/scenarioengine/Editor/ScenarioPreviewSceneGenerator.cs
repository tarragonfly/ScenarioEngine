using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.SceneManagement;

using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

using static ScenarioEngine.ScenarioCheck;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor
{
    /// <summary>What a test run plays: the scenario, where it starts, and the test-run setup.</summary>
    public sealed class ScenarioPreviewRequest
    {
        public string ScenarioId;
        public int StartCommandIndex;
        public List<ScenarioPreviewSettings.VariableOverride> VariableOverrides;
        /// <summary>Unsaved edits to play instead of the saved scenario, with the hash naming that revision.</summary>
        public IScenario WorkingScenario;
        public string WorkingRevisionHash;
        public ScenarioPreviewStartMode StartMode = ScenarioPreviewStartMode.StartCleanAtSelection;
        public List<ScenarioPreviewDecision> Decisions;
        public uint RandomSeed = ScenarioPreviewSettings.DefaultRandomSeed;
    }

    /// <summary>Creates an additive, unsaved preview scene without touching gameplay scenes.</summary>
    public static class ScenarioPreviewSceneGenerator
    {
        private const string DefaultPanelSettingsGuid = "4682f21a32df3844085eab3a45090f89";

        public static bool TryStartPreview(ScenarioPreviewRequest request, out string error)
        {
            error = null;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return Fail(out error, "Stop Play Mode before starting another preview.");
            if (request.WorkingScenario == null && !TryValidateAllScenarios(out error)) return false;

            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(
                ScenarioEngineSettings.instance.ScenarioDatabasePath);
            if (database == null)
                return Fail(out error, "Scenario database is unavailable.");
            ScenarioBlackboardPreset preset = AssetDatabase.LoadAssetAtPath<ScenarioBlackboardPreset>(
                ScenarioEngineSettings.instance.BlackboardPresetPath);
            List<ScenarioVariableOverride> overrides = ConvertOverrides(request.VariableOverrides);
            if (!TryValidatePreviewScenario(request, database, preset, overrides,
                    out List<InferredVariable> workingInferredVariables, out string revisionHash, out error))
                return false;
            IScenario rootScenario = request.WorkingScenario ?? database.GetScenario(request.ScenarioId);
            if (request.WorkingScenario == null && rootScenario is Object rootAsset && EditorUtility.IsDirty(rootAsset))
                return Fail(out error, "Save the selected asset scenario before previewing.");
            List<string> dependencyIds = new List<string>();
            List<string> dependencyHashes = new List<string>();
            if (!TryCollectLinkedScenarios(database, rootScenario, request.ScenarioId, dependencyIds,
                    dependencyHashes, out error)) return false;

            if (!TryLoadPanelSettings(ScenarioEngineSettings.instance.PreviewPanelSettingsPath,
                    out PanelSettings panelSettings, out error)) return false;
            if (!TryLoadRunnerPrefab(ScenarioEngineSettings.instance.RunnerPrefabPath, out GameObject runnerPrefab, out error))
                return false;

            ScenarioPreviewLifecycle.ClosePreviewScene();
            try
            {
                Scene previewScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                previewScene.name = ScenarioPreviewLifecycle.PreviewSceneName;
                GameObject previewObject = new GameObject("Scenario Preview Host");
                SceneManager.MoveGameObjectToScene(previewObject, previewScene);
                ScenarioRunner runner = AddPreviewRunner(runnerPrefab, previewScene, previewObject, database, preset);
                AddAudioListenerIfNoneIsEnabled(previewObject, runner);
                UIDocument document = previewObject.AddComponent<UIDocument>();
                document.panelSettings = panelSettings;
                ScenarioPreviewHost host = previewObject.AddComponent<ScenarioPreviewHost>();
                host.Configure(runner, request.ScenarioId, request.StartCommandIndex, overrides);
                host.ConfigureRevision(revisionHash, "Logic Preview");
                host.ConfigureSetup(request.StartMode, request.Decisions, request.RandomSeed);
                host.ConfigureDependencies(dependencyIds, dependencyHashes, ScenarioContentHash.CalculateForPreset(preset));
                if (request.WorkingScenario != null) host.ConfigureScenario(request.WorkingScenario, workingInferredVariables);
                ScenarioPreviewLifecycle.Track(previewScene);
                ScenarioRuntimeTraceBridge.RegisterPreviewRunner(runner);
                EditorSceneManager.SetActiveScene(previewScene);
                ScenarioPreviewSettings.MarkPreviewStartPending();
                EditorApplication.isPlaying = true;
                return true;
            }
            catch (System.Exception exception)
            {
                error = $"Preview scene creation failed: {exception.Message}";
                ScenarioPreviewSettings.ClearPreviewStartPending();
                ScenarioPreviewLifecycle.ClosePreviewScene();
                Debug.LogError($"[ScenarioPreview] {error}");
                return false;
            }
        }

        internal static ScenarioRunner AddPreviewRunner(GameObject runnerPrefab, Scene previewScene, GameObject hostObject,
            ScenarioDatabase database, ScenarioBlackboardPreset preset)
        {
            ScenarioRunner runner = runnerPrefab == null
                ? hostObject.AddComponent<ScenarioRunner>()
                : ((GameObject)PrefabUtility.InstantiatePrefab(runnerPrefab, previewScene)).GetComponentInChildren<ScenarioRunner>(true);
            using SerializedObject serializedRunner = new SerializedObject(runner);
            serializedRunner.FindProperty(nameof(ScenarioRunner.Database)).objectReferenceValue = database;
            serializedRunner.FindProperty("_defaultPreset").objectReferenceValue = preset;
            serializedRunner.ApplyModifiedPropertiesWithoutUndo();
            AddVoicePlayerIfMissing(runner, database);
            return runner;
        }

        internal static void AddAudioListenerIfNoneIsEnabled(GameObject previewObject, ScenarioRunner runner)
        {
            if (runner == null || runner.VoicePlayer == null && !HasVoicePlayer(runner)) return;
            if (Array.Exists(Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude), listener => listener.enabled)) return;
            previewObject.AddComponent<AudioListener>();
        }

        private static bool HasVoicePlayer(ScenarioRunner runner) =>
            Array.Exists(runner.transform.root.GetComponentsInChildren<ScenarioVoicePlayer>(true), player => player.Runner == runner);

        private static void AddVoicePlayerIfMissing(ScenarioRunner runner, ScenarioDatabase database)
        {
            if (database == null || database.Voices == null || HasVoicePlayer(runner)) return;

            ScenarioVoicePlayer player = runner.gameObject.AddComponent<ScenarioVoicePlayer>();
            using SerializedObject serializedPlayer = new SerializedObject(player);
            serializedPlayer.FindProperty("_runner").objectReferenceValue = runner;
            serializedPlayer.ApplyModifiedPropertiesWithoutUndo();
        }

        internal static bool TryLoadRunnerPrefab(string path, out GameObject runnerPrefab, out string problem)
        {
            runnerPrefab = null;
            problem = null;
            if (string.IsNullOrWhiteSpace(path)) return true;

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) return Fail(out problem, $"No prefab at the Runner Prefab path '{path}'.");
            if (prefab.GetComponentInChildren<ScenarioRunner>(true) == null)
                return Fail(out problem, $"The Runner Prefab '{path}' has no ScenarioRunner.");

            runnerPrefab = prefab;
            return true;
        }

        internal static bool TryLoadPanelSettings(string path, out PanelSettings panelSettings, out string problem)
        {
            problem = null;
            bool usesDefault = string.IsNullOrWhiteSpace(path);
            panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(
                usesDefault ? AssetDatabase.GUIDToAssetPath(DefaultPanelSettingsGuid) : path);
            if (panelSettings != null) return true;

            return Fail(out problem, usesDefault
                ? "The PanelSettings asset that comes with Scenario Engine is missing. Set Panel Settings in Tools > Scenario Engine > Configuration."
                : $"No PanelSettings at the Panel Settings path '{path}'.");
        }

        /// <summary>A saved scenario previews only after a full validation pass, which also updates the generated database.</summary>
        private static bool TryValidateAllScenarios(out string error)
        {
            error = null;
            ScenarioValidationResult validation = ScenarioBuildValidator.ValidateProject(updateDatabase: true);
            return !validation.HasErrors || Fail(out error, "Scenario validation failed. Resolve errors before previewing.");
        }

        /// <summary>
        /// Checks the scenario about to play (saved, or the working edits) and resolves the
        /// revision hash the preview verifies at startup.
        /// </summary>
        private static bool TryValidatePreviewScenario(ScenarioPreviewRequest request, ScenarioDatabase database,
            ScenarioBlackboardPreset preset, List<ScenarioVariableOverride> overrides,
            out List<InferredVariable> workingInferredVariables, out string revisionHash, out string error)
        {
            error = null;
            workingInferredVariables = null;
            revisionHash = null;
            if (request.WorkingScenario == null)
            {
                if (!ScenarioPreviewValidator.TryValidate(database, preset, request.ScenarioId,
                        request.StartCommandIndex, overrides, out error)) return false;
                revisionHash = database.GetContentHash(request.ScenarioId);
            }
            else
            {
                if (!ValidateWorkingScenario(request.WorkingScenario, database, out error,
                        out workingInferredVariables)) return false;
                List<InferredVariable> inferred = workingInferredVariables;
                if (!ScenarioPreviewValidator.TryValidateScenario(preset, request.WorkingScenario,
                        request.StartCommandIndex, overrides, out error,
                        key => InferredVariable.FindType(inferred, key))) return false;
                revisionHash = request.WorkingRevisionHash;
            }

            return !string.IsNullOrEmpty(revisionHash) ||
                   Fail(out error, "The scenario is not ready to preview. Resolve the reported content or source-write error.");
        }

        /// <summary>Walks every scenario the preview can reach; each linked scenario must exist and be saved.</summary>
        private static bool TryCollectLinkedScenarios(ScenarioDatabase database, IScenario rootScenario,
            string rootScenarioId, List<string> dependencyIds, List<string> dependencyHashes, out string error)
        {
            error = null;
            Queue<string> pending = new Queue<string>();
            foreach (ScenarioReferenceUsage reference in ScenarioSemanticAnalyzer.AnalyzeCommands(rootScenario.Commands).References)
                pending.Enqueue(reference.TargetId);
            HashSet<string> visited = new HashSet<string>(System.StringComparer.Ordinal) { rootScenarioId };
            while (pending.Count > 0)
            {
                string id = pending.Dequeue();
                if (!visited.Add(id)) continue;
                IScenario dependency = database.GetScenario(id);
                if (dependency == null) return Fail(out error, "Linked scenario is unavailable: " + id);
                if (dependency is Object dependencyAsset && EditorUtility.IsDirty(dependencyAsset))
                    return Fail(out error, "Save the linked asset scenario before previewing: " + id);
                dependencyIds.Add(id);
                dependencyHashes.Add(database.GetContentHash(id));
                foreach (ScenarioReferenceUsage reference in ScenarioSemanticAnalyzer.AnalyzeCommands(dependency.Commands).References)
                    pending.Enqueue(reference.TargetId);
            }

            return true;
        }

        private static List<ScenarioVariableOverride> ConvertOverrides(
            List<ScenarioPreviewSettings.VariableOverride> values)
        {
            List<ScenarioVariableOverride> result = new List<ScenarioVariableOverride>();
            if (values == null) return result;
            for (int valueIndex = 0; valueIndex < values.Count; valueIndex++)
            {
                ScenarioPreviewSettings.VariableOverride value = values[valueIndex];
                if (value == null) continue;
                result.Add(new ScenarioVariableOverride {Key = value.Key, Value = value.Value, Type = value.Type});
            }

            return result;
        }

        /// <param name="inferredVariables">Variable types inferred from the saved project with the working edits in place.</param>
        internal static bool ValidateWorkingScenario(IScenario working, ScenarioDatabase database, out string error,
            out List<InferredVariable> inferredVariables)
        {
            error = null;
            ScenarioProjectIndex index = ScenarioProjectIndex.Refresh();
            index.TryGetEntry(working.ScenarioId, out ScenarioProjectIndexEntry workingEntry);
            List<ScenarioDiagnostic> diagnostics = CollectWorkingScenarioDiagnostics(working, index, workingEntry,
                out inferredVariables);
            foreach (ScenarioDiagnostic diagnostic in diagnostics)
                if (diagnostic.Severity == ScenarioDiagnosticSeverity.Error)
                    return Fail(out error, "Your current edits cannot be previewed: " + diagnostic);
            foreach (ScenarioTextId item in ScenarioTextIds.GetLocations(working.Commands))
                if (string.IsNullOrWhiteSpace(item.Id))
                    return Fail(out error, "Some lines in your current edits have invalid IDs. Resolve the source-write error before previewing.");
            return TryValidateLinkedScenarios(working, index, database, out error);
        }

        /// <summary>Every diagnostic that applies to the working edits, including project setup problems.</summary>
        private static List<ScenarioDiagnostic> CollectWorkingScenarioDiagnostics(IScenario working,
            ScenarioProjectIndex index, ScenarioProjectIndexEntry workingEntry,
            out List<InferredVariable> inferredVariables)
        {
            ScenarioWorkingBufferValidation validation = ScenarioProjectValidator.ValidateWorkingBuffer(working.ScenarioId,
                workingEntry?.AssetPath, working.Commands, null, index.ValidationInputs,
                index.GetReferencesExcludingSource(working.ScenarioId));
            List<ScenarioDiagnostic> diagnostics = new List<ScenarioDiagnostic>(validation.ContentDiagnostics);
            // Variable types and clashes with the edits in place, so the preview checks and runs what is being tested.
            List<ScenarioDiagnostic> catalogDiagnostics = new List<ScenarioDiagnostic>();
            inferredVariables = new List<InferredVariable>();
            foreach (KeyValuePair<string, VariableType> pair in ScenarioVariableCatalog.InferWithWorkingScenario(index,
                         working.ScenarioId, workingEntry?.AssetPath, working.Commands, catalogDiagnostics))
                inferredVariables.Add(new InferredVariable { Key = pair.Key, Type = pair.Value });
            foreach (ScenarioDiagnostic diagnostic in catalogDiagnostics)
                if (string.Equals(diagnostic.AssetPath, workingEntry?.AssetPath, System.StringComparison.Ordinal))
                    diagnostics.Add(diagnostic);
            diagnostics.AddRange(validation.BufferReferenceDiagnostics);
            diagnostics.AddRange(validation.OverlayGraphDiagnostics);
            // Project setup errors remain relevant even when the selected saved source is replaced.
            foreach (ScenarioDiagnostic diagnostic in index.Diagnostics)
                if (diagnostic.Code != "SCN-CYCLE" && diagnostic.Code != "SCN-NESTING-DEPTH" &&
                    (ScenarioDiagnosticRows.Classify(diagnostic.Code) == ScenarioDiagnosticCategory.Configuration ||
                     ScenarioDiagnosticRows.Classify(diagnostic.Code) == ScenarioDiagnosticCategory.Identity ||
                     !index.Entries.Exists(entry => entry.AssetPath == diagnostic.AssetPath)))
                    diagnostics.Add(diagnostic);
            return diagnostics;
        }

        /// <summary>Walks every scenario the working edits can reach and checks each one is ready to play.</summary>
        private static bool TryValidateLinkedScenarios(IScenario working, ScenarioProjectIndex index,
            ScenarioDatabase database, out string error)
        {
            error = null;
            Queue<string> pending = new Queue<string>();
            HashSet<string> visited = new HashSet<string>(System.StringComparer.Ordinal) { working.ScenarioId };
            foreach (ScenarioReferenceUsage reference in ScenarioSemanticAnalyzer.AnalyzeCommands(working.Commands).References)
                pending.Enqueue(reference.TargetId);
            while (pending.Count > 0)
            {
                string id = pending.Dequeue();
                if (string.IsNullOrEmpty(id) || !visited.Add(id)) continue;
                if (!TryValidateLinkedScenario(id, index, database, out error)) return false;
                foreach (ScenarioReference reference in index.GetOutgoing(id)) pending.Enqueue(reference.TargetId);
            }
            return true;
        }

        /// <summary>One linked scenario must exist, have no errors, be saved, and be loadable before preview.</summary>
        private static bool TryValidateLinkedScenario(string id, ScenarioProjectIndex index,
            ScenarioDatabase database, out string error)
        {
            error = null;
            if (!index.TryGetEntry(id, out ScenarioProjectIndexEntry entry)) return Fail(out error, "Preview target is missing: " + id);
            foreach (ScenarioDiagnostic diagnostic in entry.Diagnostics)
                if (diagnostic.Severity == ScenarioDiagnosticSeverity.Error && diagnostic.Code != "SCN-CYCLE" && diagnostic.Code != "SCN-NESTING-DEPTH")
                    return Fail(out error, "A linked scenario needs attention before preview: " + id + ". " + diagnostic.Message);
            if (EditorUtility.IsDirty(entry.Asset)) return Fail(out error, "Save the linked scenario before preview: " + entry.AssetPath);
            if (entry.SourceKind == ScenarioSourceKind.TextScenario && database.GetTextScenario((TextAsset)entry.Asset) == null)
                return Fail(out error, "The linked scenario '" + id + "' is not ready to preview. Resolve its reported content errors.");
            return true;
        }
    }
}