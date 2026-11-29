using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    // Scenario files in the project: creating, renaming and checking scenarios, stable IDs, and following changes made outside this window.
    public sealed partial class ScenarioEditorWindow
    {
        internal void ValidateProject()
        {
            ParsePendingText();
            if (_textBuffer != null && _textBuffer.IsDirty && !TryCloseTextBuffer()) return;
            ScenarioValidationResult result = ScenarioBuildValidator.ValidateProject(updateDatabase: false);
            RefreshWorkspace(ScenarioProjectIndex.RefreshFromValidation(result));
            if (result.HasErrors) ShowNotification(new GUIContent("Found problems. See the Problems tab."));
            else ShowNotification(new GUIContent("No problems found."));
        }

        internal static void OpenNavigator()
        {
            ScenarioNavigatorWindow.Open();
        }

        internal void CreateSoScenario()
        {
            if (!TryCloseTextBuffer()) return;
            string root = ScenarioEngineSettings.instance.SoScenariosRootPath.TrimEnd('/');
            string folder = ScenarioTree.GetSelectedFolder(TreePane.SelectedItem, ScenarioSourceKind.SoScenario);
            string path = EditorUtility.SaveFilePanelInProject("Create Asset Scenario", "NewScenario", "asset",
                "Choose a name and location for the scenario asset.", folder);
            if (string.IsNullOrWhiteSpace(path) || !ValidateNewScenarioPath(path, root, out string scenarioId)) return;
            SoScenario scenario = CreateInstance<SoScenario>();
            scenario.ScenarioId = scenarioId;
            AssetDatabase.CreateAsset(scenario, path);
            AssetDatabase.SaveAssetIfDirty(scenario);
            RescanProject();
            SelectScenario(scenario.ScenarioId);
        }

        internal void CreateTextScenario()
        {
            if (!TryCloseTextBuffer()) return;
            string root = ScenarioEngineSettings.instance.TextScenariosRootPath.TrimEnd('/');
            string folder = ScenarioTree.GetSelectedFolder(TreePane.SelectedItem, ScenarioSourceKind.TextScenario);
            string path = EditorUtility.SaveFilePanelInProject("Create Text Scenario", "NewScenario", ScenarioImporter.Extension,
                "Choose a name and location for the scenario text file.", folder);
            if (string.IsNullOrWhiteSpace(path) || !ValidateNewScenarioPath(path, root, out string scenarioId)) return;
            try
            {
                BeginSelfGeneratedImport();
                FileStore.WriteTextAtomic(path, "NAR: New dialogue");
                FileStore.ImportAsset(path);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ScenarioEditorWindow] Could not create '{path}': {exception.Message}");
                EditorUtility.DisplayDialog("Scenario Creation Failed", exception.Message, "OK");
                return;
            }

            RescanProject();
            SelectScenario(scenarioId);
        }

        internal bool ValidateNewScenarioPath(string path, string configuredRoot, out string scenarioId)
        {
            scenarioId = Path.GetFileNameWithoutExtension(path)?.Trim();
            string rootPrefix = configuredRoot.TrimEnd('/') + "/";
            if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog("Invalid Scenario Location",
                    $"Scenarios must be created under '{configuredRoot}'.", "OK");
                return false;
            }

            return ValidateScenarioName(scenarioId, null, showDialog: true);
        }

        internal bool ValidateScenarioName(string scenarioId, string currentId, bool showDialog)
        {
            string error = null;
            if (string.IsNullOrWhiteSpace(scenarioId)) error = "Scenario name must not be empty.";
            else if (scenarioId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || scenarioId.Contains("/") ||
                     scenarioId.Contains("\\")) error = $"'{scenarioId}' is not a valid scenario filename.";
            else if (_index != null)
            {
                for (int entryIndex = 0; entryIndex < _index.Entries.Count; entryIndex++)
                {
                    string existingId = _index.Entries[entryIndex].ScenarioId;
                    if (string.Equals(existingId, currentId, StringComparison.Ordinal)) continue;
                    if (string.Equals(existingId, scenarioId, StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"Scenario ID '{scenarioId}' is already in use.";
                        break;
                    }
                }
            }

            if (error == null) return true;
            if (showDialog) EditorUtility.DisplayDialog("Invalid Scenario Name", error, "OK");
            return false;
        }

        internal void RenameSelectedScenario(string requestedName, TextField field)
        {
            if (_selectedEntry == null) return;
            string oldId = _selectedEntry.ScenarioId;
            string newId = requestedName?.Trim();
            if (string.Equals(oldId, newId, StringComparison.Ordinal)) return;
            if (!ValidateScenarioName(newId, oldId, showDialog: true))
            {
                field.SetValueWithoutNotify(oldId);
                return;
            }

            if (!TryCloseTextBuffer())
            {
                field.SetValueWithoutNotify(oldId);
                return;
            }

            if (!TryRenameScenario(oldId, newId, out string error, confirm: true))
            {
                field.SetValueWithoutNotify(oldId);
                if (!string.IsNullOrEmpty(error)) EditorUtility.DisplayDialog("Scenario Rename Failed", error, "OK");
                return;
            }

            DisposeTextBuffer();
            StepInspector.CloseSerializedScenario();
            _selectedScenarioId = newId;
            _selectedCommandIndex = -1;
            RescanProject();
        }

        internal bool TryRenameScenario(string oldId, string newId, out string error, bool confirm = false)
        {
            error = null;
            try
            {
                ScenarioRename.RequireSavedScenarioEdits();
                BeginSelfGeneratedImport();
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                using ScenarioRename rename = ScenarioRename.Prepare(ScenarioProjectIndex.Refresh(),
                    _selectedEntry.AssetGuid, oldId, newId, FileStore);
                if (confirm && !EditorUtility.DisplayDialog("Rename Scenario",
                        $"Rename '{oldId}' to '{newId}'?\n\nAffected sources and identities:\n{rename.Description}",
                        "Rename And Migrate", "Cancel")) return false;
                return rename.Apply(out error);
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        internal static bool HasReference(ScenarioProjectIndexEntry entry, string scenarioId)
        {
            for (int referenceIndex = 0; referenceIndex < entry.ReferenceUsages.Count; referenceIndex++)
            {
                if (string.Equals(entry.ReferenceUsages[referenceIndex].TargetId, scenarioId,
                        StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private void WriteVoiceKeys(VoiceKeyAction action)
        {
            if (_selectedEntry == null) return;
            string title = action == VoiceKeyAction.AddVoiceKeys ? "Add @voice keys" : "Freeze autovoice keys";
            ScenarioVoiceFacts voice = ScenarioVoiceFacts.CollectForProject();
            if (!voice.HasLibrary)
            {
                ShowNotification(new GUIContent("The scenario database has no voice library."));
                return;
            }

            HashSet<string> takenKeys = VoiceKeySuggestions.CollectTakenKeys(
                ScenarioProjectIndex.Current.Entries.Select(entry => (IReadOnlyList<CommandBase>)entry.Commands), voice);
            if (_selectedEntry.Asset is SoScenario scenario) WriteVoiceKeysToAsset(scenario, action, voice, takenKeys, title);
            else WriteVoiceKeysToText(action, voice, takenKeys, title);
        }

        private void WriteVoiceKeysToAsset(SoScenario scenario, VoiceKeyAction action, ScenarioVoiceFacts voice, HashSet<string> takenKeys,
            string title)
        {
            try
            {
                ScenarioVoiceKeyWriter.TryWriteAssetScenario(scenario, action, voice, takenKeys,
                    plan => EditorUtility.DisplayDialog(title, plan.Summary(action), "Write", "Cancel"), false, out string message);
                if (message != null) ShowNotification(new GUIContent(message));
            }
            catch (Exception exception) { ShowNotification(new GUIContent(exception.Message)); }
            UpdateSaveButtonState();
            QueueSemanticRefresh();
        }

        private void WriteVoiceKeysToText(VoiceKeyAction action, ScenarioVoiceFacts voice, HashSet<string> takenKeys, string title)
        {
            CreateTextBuffer();
            ParsePendingText();
            if (_textBuffer.HasErrors) return;
            if (_textBuffer.IsDirty)
            {
                ShowNotification(new GUIContent("Save or revert this scenario's changes first."));
                return;
            }

            try
            {
                VoiceKeyPlan plan = ScenarioVoiceKeyWriter.Plan(action, _textBuffer.ScenarioId, _textBuffer.Commands, voice, takenKeys);
                if (plan.Insertions.Count == 0)
                {
                    ShowNotification(new GUIContent(plan.LinesWithoutSuggestion.Count > 0 ? plan.Summary(action) : "No line needs a @voice key."));
                    return;
                }

                string revised = ScenarioVoiceKeyWriter.ApplyToText(_textBuffer.Text, plan);
                if (ScenarioDiagnostic.AnyErrors(ScenarioTextParser.ParseDocument(revised, _textBuffer.ScenarioId).Diagnostics))
                {
                    ShowNotification(new GUIContent("The @voice lines would make this scenario fail to parse, so nothing was written."));
                    return;
                }

                if (!EditorUtility.DisplayDialog(title, plan.Summary(action), "Write", "Cancel")) return;
                RecordTextEdit(title);
                _textBuffer.ApplyText(revised);
                UpdateUnsavedState();
                RefreshTextViews();
                ScheduleRecoverySnapshot();
            }
            catch (Exception exception) { ShowNotification(new GUIContent(exception.Message)); }
        }

        private void ChangeStableIds(ScenarioStableIdAction action)
        {
            if (_selectedEntry == null) return;
            if (_selectedEntry.Asset is SoScenario scenario)
            {
                try
                {
                    Undo.RecordObject(scenario, "Update stable IDs");
                    if (ScenarioStableIds.ChangeIds(scenario.Commands, action,
                        AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(scenario))) > 0) EditorUtility.SetDirty(scenario);
                }
                catch (Exception exception) { ShowNotification(new GUIContent(exception.Message)); }
                UpdateSaveButtonState();
                QueueSemanticRefresh();
                return;
            }
            CreateTextBuffer();
            ParsePendingText();
            if (_textBuffer.HasErrors) return;
            try
            {
                RecordTextEdit("Update stable IDs");
                _textBuffer.ApplyText(ScenarioStableIds.Rewrite(_textBuffer.Text, _textBuffer.ScenarioId, action, out _, _textBuffer.AssetGuid));
                UpdateUnsavedState();
                RefreshTextViews();
                ScheduleRecoverySnapshot();
            }
            catch (Exception exception) { ShowNotification(new GUIContent(exception.Message)); }
        }

        /// <summary>
        /// Coalesces bursts of Unity project-change notifications into one workspace refresh
        /// and ignores notifications caused by this window's own writes and imports.
        /// </summary>
        internal void HandleProjectChanged()
        {
            if (_selfImportDepth > 0) return;
            if (_projectRefreshQueued) return;
            _projectRefreshQueued = true;
            EditorApplication.delayCall += RunQueuedProjectRefresh;
        }

        private void HandleLookupRefreshed()
        {
            if (TreePane.Tree == null) return;
            RefreshProjectViews();
        }

        internal void RunQueuedProjectRefresh()
        {
            _projectRefreshQueued = false;
            if (this == null) return;
            ApplyProjectChange();
        }

        /// <summary>
        /// Reconciles the workspace with the project by GUID first, so moves and renames keep
        /// the selection and dirty text while user decisions control replacement of unsaved text.
        /// </summary>
        internal void ApplyProjectChange()
        {
            if (_selfImportDepth > 0) return;
            _selfImportDepth++;
            try
            {
                if (_textBuffer == null)
                {
                    ReconcileAssetSelectionByGuid();
                    return;
                }

                string resolvedPath = FileStore.ResolvePath(_textBuffer.AssetGuid);
                if (string.IsNullOrEmpty(_textBuffer.AssetGuid) || string.IsNullOrEmpty(resolvedPath) ||
                    !FileStore.FileExists(resolvedPath))
                {
                    PersistRecoverySnapshot(force: true);
                    if (_textBuffer.IsDirty)
                    {
                        // Deletion with unsaved text: Save As / Discard / Cancel. Cancel leaves
                        // the orphan buffer and selection untouched.
                        ResolveMissingAsset();
                    }
                    else
                    {
                        DisposeTextBuffer();
                        RescanProject();
                    }

                    return;
                }

                bool moved = !string.Equals(_textBuffer.AssetPath, resolvedPath, StringComparison.Ordinal);
                if (moved) ApplyMovedTextAsset(resolvedPath);

                string diskText = FileStore.ReadText(resolvedPath) ?? string.Empty;
                if (string.Equals(diskText, _textBuffer.SourceText ?? string.Empty, StringComparison.Ordinal))
                {
                    _textBuffer.ClearExternalConflict();
                    UpdateUnsavedState();
                    RebuildConflictBanner();
                    EditAsText.RebuildConflictRow(_textEditorWindow);
                    if (moved)
                    {
                        // A move or rename changes the scenario ID, so the parsed document and
                        // working-buffer semantics must be rebuilt before the views refresh.
                        RefreshBufferAfterExternalChange();
                        RescanProject();
                    }
                    else
                    {
                        // Other project content changes while this file is unchanged. The
                        // buffer is never replaced here, so no close decision is required:
                        // project-wide data combines saved entries with the open buffer and
                        // identity keeps following the buffer's GUID.
                        RefreshProjectViews();
                    }

                    return;
                }

                if (_textBuffer.IsDirty)
                {
                    // Preserve baseline, local buffer, and disk text; the conflict workflow decides.
                    _textBuffer.SetExternalConflict(diskText);
                    PersistRecoverySnapshot(force: true);
                    UpdateUnsavedState();
                    RebuildConflictBanner();
                    EditAsText.RebuildConflictRow(_textEditorWindow);
                    ResolveExternalConflict();
                    return;
                }

                _textBuffer.ReloadFrom(diskText);
                UpdateUnsavedState();
                EditAsText.Field?.SetValueWithoutNotify(_textBuffer.Text ?? string.Empty);
                // ReloadFrom only swaps text: the document, commands, and semantic results must
                // be rebuilt or the views keep describing the previous revision.
                RefreshBufferAfterExternalChange();
                RescanProject();
            }
            catch (Exception exception)
            {
                Debug.LogError($"[ScenarioEditorWindow] Project refresh failed: {exception.Message}");
            }
            finally
            {
                _selfImportDepth--;
            }
        }

        /// <summary>
        /// Reparses the working buffer and recomputes its semantic results after the text or
        /// identity changed outside the normal debounced edit path.
        /// </summary>
        internal void RefreshBufferAfterExternalChange()
        {
            if (_textBuffer == null) return;
            _parsePending = true;
            FlushPendingParse();
        }

        /// <summary>
        /// Rebuilds project-wide scenario data around the open working buffer. The buffer
        /// keeps its text, baseline, and asset identity: only project-derived data and the
        /// views that display it are replaced. Command cards are left alone because they
        /// describe parsed buffer commands, which did not change.
        /// </summary>
        internal void RefreshProjectViews()
        {
            _index = IndexRefresh();
            // Rebind only to this buffer's own asset. A different asset that reused the
            // scenario ID must not replace the selected scenario while the buffer is open.
            ScenarioProjectIndexEntry sameAsset = FindEntryForOpenBufferAsset();
            if (sameAsset != null) _selectedEntry = sameAsset;
            RefreshWorkingBufferSemantics();
            Links.Rebuild();
            RebuildTextDiagnostics();
            Search.Rebuild(rebuildUnfilteredTree: true);
            UpdateStatusLabel();
        }

        private void ApplyMovedTextAsset(string resolvedPath)
        {
            _textBuffer.AssetPath = resolvedPath;
            string renamedId = Path.GetFileNameWithoutExtension(resolvedPath);
            if (string.IsNullOrEmpty(renamedId)) return;
            _textBuffer.ScenarioId = renamedId;
            _selectedScenarioId = renamedId;
            if (_textEditorWindow != null)
                _textEditorWindow.titleContent = new GUIContent($"Scenario Source: {renamedId}");
        }

        private void ReconcileAssetSelectionByGuid()
        {
            string selectedGuid = null;
            if (_selectedEntry != null && !string.IsNullOrEmpty(_selectedEntry.AssetPath))
                selectedGuid = FileStore.GetGuid(_selectedEntry.AssetPath);
            RescanProject();
            if (string.IsNullOrEmpty(selectedGuid)) return;
            string currentPath = FileStore.ResolvePath(selectedGuid);
            if (string.IsNullOrEmpty(currentPath)) return;
            ScenarioProjectIndexEntry entry = FindEntryByAssetPath(currentPath);
            if (entry == null || string.Equals(entry.ScenarioId, _selectedScenarioId, StringComparison.Ordinal)) return;
            SetSelectedEntry(entry);
            RebuildCommandArea();
            Links.Rebuild();
            Problems.Rebuild();
            Search.Rebuild(rebuildUnfilteredTree: true);
            UpdateStatusLabel();
        }

        /// <summary>
        /// Wraps this window's own asset writes and imports so the resulting project-change
        /// notifications cannot re-enter the workspace refresh or repeat prompts.
        /// </summary>
        internal void BeginSelfGeneratedImport()
        {
            _selfImportDepth++;
            EditorApplication.delayCall += EndSelfGeneratedImport;
        }

        internal void EndSelfGeneratedImport()
        {
            if (_selfImportDepth > 0) _selfImportDepth--;
        }
    }
}