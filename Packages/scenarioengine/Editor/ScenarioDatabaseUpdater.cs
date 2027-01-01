using System;
using System.Collections.Generic;
using System.IO;

using UnityEditor;
using UnityEngine;

namespace ScenarioEngine.Editor
{
    public sealed class ScenarioDatabaseUpdater : AssetPostprocessor
    {
        private static bool s_lookupRefreshQueued;
        private static bool s_repairAll;
        private static readonly HashSet<string> s_changedSources = new HashSet<string>();
        internal static event Action LookupRefreshed;

        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (importedAssets.Length + deletedAssets.Length + movedAssets.Length + movedFromAssetPaths.Length > 0)
            {
                ScenarioProjectIndex.Invalidate();
                foreach (string path in importedAssets) if (IsScenarioSource(path)) s_changedSources.Add(path);
                foreach (string path in movedAssets) if (IsScenarioSource(path)) s_changedSources.Add(path);
                if (HasScenarioLookupChanges(importedAssets) || HasScenarioLookupChanges(deletedAssets) ||
                    HasScenarioLookupChanges(movedAssets) || HasScenarioLookupChanges(movedFromAssetPaths))
                    QueueLookupRefresh();
            }
        }

        [InitializeOnLoadMethod]
        private static void SubscribeToPlayModeStateChanged()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            s_repairAll = true;
            QueueLookupRefresh();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode) QueueLookupRefresh();
            if (state != PlayModeStateChange.ExitingEditMode) return;
            if (ScenarioPreviewSettings.IsPreviewStartPending) return;
            if (!ScenarioEngineSettings.IsSetUpInProject) return;

            if (!ValidateBeforePlayMode(ScenarioEngineSettings.instance.PlayModeValidation))
                EditorApplication.isPlaying = false;
        }

        internal static bool ValidateBeforePlayMode(ScenarioPlayModeValidation validation)
        {
            if (validation == ScenarioPlayModeValidation.Skip) return true;

            ScenarioValidationResult result = ScenarioBuildValidator.ValidateProject(updateDatabase: true);
            if (!result.HasErrors) return true;

            for (int i = 0; i < result.Diagnostics.Count; i++)
            {
                if (result.Diagnostics[i].Severity == ScenarioDiagnosticSeverity.Error)
                    Debug.LogError($"[ScenarioValidation] {result.Diagnostics[i]}");
            }

            if (validation == ScenarioPlayModeValidation.LogErrorsAndEnter)
            {
                Debug.LogWarning("[ScenarioValidation] Entering Play Mode with scenario validation errors. Validation did not update the scenario database.");
                return true;
            }

            Debug.LogError("[ScenarioValidation] Entering Play Mode was blocked by scenario validation errors.");
            return false;
        }

        [MenuItem("Tools/Scenario Engine/Force Update Scenario Database")]
        public static void UpdateDatabaseFromMenu()
        {
            ScenarioValidationResult result = ScenarioBuildValidator.ValidateProject(updateDatabase: true);
            if (result.HasErrors) Debug.LogError("[ScenarioValidation] Database was not updated because validation failed.");
        }

        public static void OnScenarioIdChanged(SoScenario scenario)
        {
            ScenarioProjectIndex.Invalidate();
            QueueLookupRefresh();
        }

        public static bool UpdateDatabase(ScenarioValidationResult result = null)
        {
            if (File.Exists(ScenarioRename.RecoveryPath)) return false;
            result ??= ScenarioProjectValidator.Validate();
            if (result.IsQuickCheck)
            {
                result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, "SCN-FULL-CHECK-REQUIRED",
                    "This operation requires full validation. Automatic lookup maintenance does not certify content. Run Validate All Scenarios first."));
                return false;
            }
            if (result.HasErrors) return false;
            ScenarioBuildValidator.ValidateProjectBindings(result);
            ScenarioBuildValidator.ValidateProjectBuildScenes(result);
            if (result.HasErrors) return false;

            return WriteLookupCatalog(result);
        }

        internal static bool RefreshLookupCatalog()
        {
            if (File.Exists(ScenarioRename.RecoveryPath)) return false;
            ScenarioValidationResult checks = ScenarioProjectIndex.Current.SavedScenarioChecks;
            // Conflicting IDs or failed discovery must not replace a coherent lookup with a partial one.
            if (checks == null || !checks.HasCompleteScenarioList) return false;
            return WriteLookupCatalog(checks);
        }

        private static bool WriteLookupCatalog(ScenarioValidationResult result)
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(settings.ScenarioDatabasePath);
            if (database == null)
            {
                Debug.LogError($"[ScenarioValidation] Scenario database asset was not found at '{settings.ScenarioDatabasePath}'.");
                return false;
            }

            database.ClearParsedTextCache();
            bool changed = database.AssignRandomIdentityIfMissing();
            if (!MatchesCatalog(database, result))
            {
                changed = true;
                database.SoScenarios.Clear();
                database.TextScenarios.Clear();
                foreach (KeyValuePair<string, SoScenario> entry in result.SoScenarios)
                    database.SoScenarios.Add(entry.Key, entry.Value);
                foreach (KeyValuePair<string, TextAsset> entry in result.TextScenarios)
                    database.TextScenarios.Add(entry.Key, entry.Value);
                database.InferredVariables.Clear();
                foreach (KeyValuePair<string, VariableType> entry in result.Inputs.InferredVariables)
                    database.InferredVariables.Add(new InferredVariable { Key = entry.Key, Type = entry.Value });
                database.Characters = ScenarioCharacterCatalog.LoadCast();
                database.SetScenarioAssetGuids(CollectScenarioAssetGuids(result));
            }

            if (changed || EditorUtility.IsDirty(database))
            {
                EditorUtility.SetDirty(database);
                AssetDatabase.SaveAssetIfDirty(database);
            }

            if (EditorUtility.IsDirty(database))
            {
                Debug.LogError($"[ScenarioValidation] The scenario database at '{settings.ScenarioDatabasePath}' could not be saved. Make it writable, then run Validate All Scenarios.", database);
                return false;
            }

            ScenarioProjectIndex.ClearResolvedLookupDiagnostic();
            LookupRefreshed?.Invoke();
            return true;
        }

        private static bool HasScenarioLookupChanges(string[] paths)
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            foreach (string path in paths)
            {
                if (string.Equals(path, settings.ScenarioDatabasePath, StringComparison.Ordinal)) continue;
                if (IsUnderRoot(path, settings.SoScenariosRootPath) ||
                    IsUnderRoot(path, settings.TextScenariosRootPath) ||
                    string.Equals(path, settings.CharactersAssetPath, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool IsUnderRoot(string path, string root)
        {
            if (string.IsNullOrEmpty(root)) return false;
            root = root.TrimEnd('/');
            return string.Equals(path, root, StringComparison.Ordinal) ||
                   path.StartsWith(root + "/", StringComparison.Ordinal);
        }

        private static bool IsScenarioSource(string path)
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            return (ScenarioImporter.IsTextScenarioPath(path) && IsUnderRoot(path, settings.TextScenariosRootPath)) ||
                (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) && IsUnderRoot(path, settings.SoScenariosRootPath));
        }

        private static void QueueLookupRefresh()
        {
            if (s_lookupRefreshQueued) return;
            s_lookupRefreshQueued = true;
            EditorApplication.delayCall += RefreshQueuedLookupCatalog;
        }

        private static void RefreshQueuedLookupCatalog()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += RefreshQueuedLookupCatalog;
                return;
            }
            s_lookupRefreshQueued = false;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            try
            {
                string[] changed = new string[s_changedSources.Count];
                s_changedSources.CopyTo(changed);
                s_changedSources.Clear();
                string error = ScenarioStableIds.RepairSaved(s_repairAll ? null : changed);
                s_repairAll = false;
                if (error != null) Debug.LogError("[ScenarioDatabaseUpdater] Stable ID repair failed: " + error);
                RefreshLookupCatalog();
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ScenarioDatabaseUpdater] Automatic lookup refresh failed: {exception.Message}");
            }
        }

        private static Dictionary<string, string> CollectScenarioAssetGuids(ScenarioValidationResult result)
        {
            Dictionary<string, string> guids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, SoScenario> entry in result.SoScenarios)
                guids[entry.Key] = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(entry.Value));
            foreach (KeyValuePair<string, TextAsset> entry in result.TextScenarios)
                guids[entry.Key] = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(entry.Value));
            return guids;
        }

        internal static bool MatchesCatalog(ScenarioDatabase database, ScenarioValidationResult result)
        {
            if (database.SoScenarios.Count != result.SoScenarios.Count ||
                database.TextScenarios.Count != result.TextScenarios.Count) return false;
            foreach (KeyValuePair<string, SoScenario> entry in result.SoScenarios)
            {
                if (!database.SoScenarios.TryGetValue(entry.Key, out SoScenario existing) || existing != entry.Value)
                    return false;
            }

            foreach (KeyValuePair<string, TextAsset> entry in result.TextScenarios)
            {
                if (!database.TextScenarios.TryGetValue(entry.Key, out TextAsset existing) || existing != entry.Value)
                    return false;
            }

            return database.Characters == ScenarioCharacterCatalog.LoadCast() && MatchesInferredVariables(database, result) &&
                   database.HasScenarioAssetGuids(CollectScenarioAssetGuids(result));
        }

        private static bool MatchesInferredVariables(ScenarioDatabase database, ScenarioValidationResult result)
        {
            // Inferred types are written in key order, so an unchanged catalog compares item by item.
            if (database.InferredVariables == null || database.InferredVariables.Count != result.Inputs.InferredVariables.Count)
                return false;
            int index = 0;
            foreach (KeyValuePair<string, VariableType> entry in result.Inputs.InferredVariables)
            {
                InferredVariable existing = database.InferredVariables[index++];
                if (existing == null || existing.Key != entry.Key || existing.Type != entry.Value) return false;
            }

            return true;
        }

    }
}