using System;
using System.IO;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    // Saving scenarios: Save Changes, Save As for a missing file, and choosing a version when the file changed outside Unity.
    public sealed partial class ScenarioEditorWindow
    {
        internal void RebuildConflictBanner()
        {
            if (_conflictBanner == null) return;
            _conflictBanner.Clear();
            if (_textBuffer == null || !_textBuffer.HasExternalConflict) return;
            _conflictBanner.Add(new HelpBox(
                "This file was also edited outside Unity. You have unsaved changes here. " +
                "Choose Compare to see both versions before deciding which to keep.",
                HelpBoxMessageType.Warning));
            VisualElement actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.Add(new Button(CompareExternalConflict) { text = "Compare" });
            actions.Add(new Button(() => ResolveConflictChoice(ScenarioBufferConflictChoice.OverwriteDisk))
                { text = "Save My Version", tooltip = "Replace the file with your edits in Unity." });
            actions.Add(new Button(() => ResolveConflictChoice(ScenarioBufferConflictChoice.ReloadDisk))
                { text = "Use File Version", tooltip = "Discard your unsaved edits and open the version saved in the file." });
            actions.Add(new Button(() => ResolveConflictChoice(ScenarioBufferConflictChoice.Cancel)) { text = "Cancel" });
            _conflictBanner.Add(actions);
        }

        internal void CompareExternalConflict()
        {
            if (_textBuffer == null) return;
            ScenarioTextCompareWindow.Open("Compare Scenario Versions",
                "Before these edits", _textBuffer.SourceText,
                "Your edits in Unity", _textBuffer.Text,
                "File edited outside Unity", _textBuffer.DiskText);
        }

        internal void SaveAndRefreshAsset(UnityEngine.Object asset)
        {
            try
            {
                if (asset is SoScenario scenario) ScenarioStableIds.RepairAsset(scenario);
                AssetDatabase.SaveAssetIfDirty(asset);
            }
            catch (Exception exception)
            {
                Debug.LogError("[ScenarioEditorWindow] " + exception.Message);
                ShowNotification(new GUIContent(exception.Message));
                return;
            }
            RescanProject();
        }

        /// <summary>
        /// Shows an asset scenario's added, moved or deleted step right away. Like field edits, the change
        /// is only marked unsaved: Undo still works and Save Changes is what writes it to disk.
        /// </summary>
        private void MarkAssetUnsavedAndRefresh(SoScenario scenario)
        {
            try { ScenarioStableIds.RepairAsset(scenario); }
            catch (Exception exception)
            {
                Debug.LogError("[ScenarioEditorWindow] " + exception.Message);
                ShowNotification(new GUIContent(exception.Message));
            }

            EditorUtility.SetDirty(scenario);
            RescanProject();
        }

        internal void SaveSelectedScenario()
        {
            if (_textBuffer != null) SaveTextScenario();
            else if (_selectedEntry?.SourceKind == ScenarioSourceKind.SoScenario && _selectedEntry.Asset != null)
                SaveAndRefreshAsset(_selectedEntry.Asset);
            UpdateSaveButtonState();
        }

        internal bool IsSelectedScenarioUnsaved()
        {
            return _textBuffer != null ? _textBuffer.IsDirty :
                _selectedEntry?.SourceKind == ScenarioSourceKind.SoScenario &&
                _selectedEntry.Asset != null && EditorUtility.IsDirty(_selectedEntry.Asset);
        }

        internal void UpdateSaveButtonState()
        {
            bool dirty = IsSelectedScenarioUnsaved();
            if (_unsavedMarker != null) _unsavedMarker.style.display = dirty ? DisplayStyle.Flex : DisplayStyle.None;
            _saveScenarioButton?.SetEnabled(dirty);
            _saveScenarioButton?.EnableInClassList("scenario-editor__save-button--unsaved", dirty);
        }

        internal bool SaveTextScenario()
        {
            StepInspector.WriteFieldEdits();
            if (_textBuffer == null || !_textBuffer.IsDirty) return true;
            ParsePendingText();
            BeginSelfGeneratedImport();
            ScenarioBufferSaveResult result = _textBuffer.TrySave(FileStore, RecoveryStore, overwriteDisk: false,
                out string error);
            switch (result)
            {
                case ScenarioBufferSaveResult.Saved:
                    OnBufferSaved();
                    return true;
                case ScenarioBufferSaveResult.SavedWithRecoveryError:
                    // The content save succeeded; only snapshot cleanup failed. Keep the save.
                    OnBufferSaved();
                    Debug.LogWarning($"[ScenarioEditorWindow] {error}");
                    ShowNotification(new GUIContent("Saved successfully. An old recovery copy could not be removed."));
                    RefreshRecoveryBanner();
                    return true;
                case ScenarioBufferSaveResult.NotDirty:
                    return true;
                case ScenarioBufferSaveResult.MissingAsset:
                    return ResolveMissingAsset();
                case ScenarioBufferSaveResult.ExternalConflict:
                    return ResolveExternalConflict();
                case ScenarioBufferSaveResult.HasErrors:
                    ShowNotification(new GUIContent(error ?? "Fix source errors before saving this scenario."));
                    RebuildTextDiagnostics();
                    return false;
                default:
                    ShowNotification(new GUIContent(error ?? "The scenario could not be saved."));
                    Debug.LogError($"[ScenarioEditorWindow] Save failed: {error}");
                    // Best effort only; TrySave already attempted recovery and reported its outcome.
                    PersistRecoverySnapshot(force: true);
                    UpdateRecoveryState();
                    UpdateStatusLabel();
                    return false;
            }
        }

        internal void OnBufferSaved()
        {
            _recoveryAvailable = false;
            UpdateUnsavedState();
            RescanProject();
            if (_textEditorWindow != null) _textEditorWindow.RefreshFromBuffer();
        }

        internal bool ResolveMissingAsset()
        {
            ScenarioBufferMissingChoice choice = MissingAssetPrompt != null
                ? MissingAssetPrompt()
                : PromptMissingAssetDialog();
            switch (choice)
            {
                case ScenarioBufferMissingChoice.Cancel:
                    return false;
                case ScenarioBufferMissingChoice.Discard:
                    DiscardTextBuffer();
                    return true;
                default:
                    return SaveTextBufferAs();
            }
        }

        /// <summary>A three-button dialog whose last button is always Cancel; hands back the value for the pressed button.</summary>
        private static T AskThreeWay<T>(string title, string message, string firstButton, T first, string secondButton, T second, T cancel)
        {
            int choice = EditorUtility.DisplayDialogComplex(title, message, firstButton, secondButton, "Cancel");
            return choice switch
            {
                0 => first,
                1 => second,
                _ => cancel,
            };
        }

        internal static ScenarioBufferMissingChoice PromptMissingAssetDialog()

        {
            return AskThreeWay("Scenario File Missing",
                "The file for this scenario was moved or deleted and could not be found. Your edits are still here. " +
                "Choose Save As to write a new file. The old path is never recreated automatically.",
                "Save As", ScenarioBufferMissingChoice.SaveAs, "Discard", ScenarioBufferMissingChoice.Discard, ScenarioBufferMissingChoice.Cancel);
        }

        internal bool SaveTextBufferAs()
        {
            if (_textBuffer == null) return false;
            string root = ScenarioEngineSettings.instance.TextScenariosRootPath.TrimEnd('/');
            string folder = ScenarioTree.GetSelectedFolder(TreePane.SelectedItem, ScenarioSourceKind.TextScenario);
            string path = EditorUtility.SaveFilePanelInProject("Save Scenario As", "NewScenario", ScenarioImporter.Extension,
                "Choose a name and location for the new .scn file.", folder);
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (!path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog("Invalid Scenario Location",
                    $"Scenarios must be created under '{root}'.", "OK");
                return false;
            }

            string newId = Path.GetFileNameWithoutExtension(path)?.Trim();
            if (!ValidateScenarioName(newId, _textBuffer.ScenarioId, showDialog: true)) return false;
            BeginSelfGeneratedImport();
            ScenarioBufferSaveResult result = _textBuffer.TrySaveAs(FileStore, RecoveryStore, path, out string error);
            switch (result)
            {
                case ScenarioBufferSaveResult.Saved:
                case ScenarioBufferSaveResult.SavedWithRecoveryError:
                    SwitchToSavedAsFile(newId, result, error);
                    return true;
                default:
                    Debug.LogError($"[ScenarioEditorWindow] Save As failed: {error}");
                    EditorUtility.DisplayDialog("Save As Failed", error ?? "The scenario could not be saved.", "OK");
                    PersistRecoverySnapshot(force: true);
                    UpdateRecoveryState();
                    UpdateStatusLabel();
                    return false;
            }
        }

        private void SwitchToSavedAsFile(string newId, ScenarioBufferSaveResult result, string error)
        {
            _recoveryAvailable = false;
            _selectedScenarioId = newId;
            _selectedCommandIndex = -1;
            UpdateUnsavedState();
            RescanProject();
            if (result == ScenarioBufferSaveResult.SavedWithRecoveryError)
            {
                Debug.LogWarning($"[ScenarioEditorWindow] {error}");
                ShowNotification(new GUIContent("Saved to the new file. An old recovery copy could not be removed."));
                RefreshRecoveryBanner();
            }
            else if (_textEditorWindow != null)
            {
                _textEditorWindow.RefreshFromBuffer();
            }
        }

        internal bool ResolveExternalConflict()
        {
            ScenarioBufferConflictChoice choice = ConflictPrompt != null
                ? ConflictPrompt()
                : PromptConflictDialog();
            return ResolveConflictChoice(choice);
        }

        internal static ScenarioBufferConflictChoice PromptConflictDialog()
        {
            return AskThreeWay("Scenario File Changed Externally",
                "This file was edited outside Unity after you opened it. " +
                "Use Compare to see both versions. Save My Version replaces the file with your edits. Use File Version discards your unsaved edits and opens the saved file.",
                "Save My Version", ScenarioBufferConflictChoice.OverwriteDisk, "Use File Version", ScenarioBufferConflictChoice.ReloadDisk, ScenarioBufferConflictChoice.Cancel);
        }

        internal bool ResolveConflictChoice(ScenarioBufferConflictChoice choice)
        {
            if (_textBuffer == null) return true;
            switch (choice)
            {
                case ScenarioBufferConflictChoice.Cancel:
                    UpdateStatusLabel();
                    RebuildConflictBanner();
                    EditAsText.RebuildConflictRow(_textEditorWindow);
                    return false;
                case ScenarioBufferConflictChoice.ReloadDisk:
                    ReloadTextFromFile();
                    return true;
                default:
                    return SaveMyVersionOverFile();
            }
        }

        private void ReloadTextFromFile()
        {
            RecordTextEdit("Reload Scenario From Disk");
            _textBuffer.ReloadFrom(_textBuffer.DiskText ?? string.Empty);
            _textBuffer.ClearRecovery(RecoveryStore, out _);
            UpdateUnsavedState();
            EditAsText.Field?.SetValueWithoutNotify(_textBuffer.Text);
            RefreshTextViews();
            UpdateRecoveryState();
            RefreshRecoveryBanner();
        }

        private bool SaveMyVersionOverFile()
        {
            ScenarioBufferSaveResult result = _textBuffer.TrySave(FileStore, RecoveryStore, overwriteDisk: true,
                out string error);
            if (result == ScenarioBufferSaveResult.Saved ||
                result == ScenarioBufferSaveResult.SavedWithRecoveryError)
            {
                // The overwrite succeeded; only snapshot cleanup can still fail and
                // that never turns a written file into a failed save.
                OnBufferSaved();
                if (result == ScenarioBufferSaveResult.SavedWithRecoveryError)
                {
                    Debug.LogWarning($"[ScenarioEditorWindow] {error}");
                    ShowNotification(new GUIContent(
                        "Saved your edits over the file. An old recovery copy could not be removed."));
                    RefreshRecoveryBanner();
                }

                return true;
            }

            if (result == ScenarioBufferSaveResult.MissingAsset) return ResolveMissingAsset();
            ShowNotification(new GUIContent(error ?? "The scenario could not be saved."));
            Debug.LogError($"[ScenarioEditorWindow] Overwrite failed: {error}");
            PersistRecoverySnapshot(force: true);
            UpdateStatusLabel();
            RebuildConflictBanner();
            return false;
        }

        internal void DiscardTextChanges()
        {
            if (_textBuffer == null) return;
            RecordTextEdit("Discard Scenario Text Changes");
            _textBuffer.RestoreBaseline();
            _textBuffer.ClearRecovery(RecoveryStore, out _);
            UpdateUnsavedState();
            EditAsText.Field?.SetValueWithoutNotify(_textBuffer.Text ?? string.Empty);
            ReloadCleanBufferFromDiskIfChanged();
            RefreshTextViews();
            UpdateRecoveryState();
            RefreshRecoveryBanner();
        }

        internal void ReloadCleanBufferFromDiskIfChanged()
        {
            if (_textBuffer == null || _textBuffer.IsDirty) return;
            string resolvedPath = FileStore.ResolvePath(_textBuffer.AssetGuid);
            if (string.IsNullOrEmpty(resolvedPath) || !FileStore.FileExists(resolvedPath)) return;
            string diskText = FileStore.ReadText(resolvedPath) ?? string.Empty;
            if (string.Equals(diskText, _textBuffer.SourceText ?? string.Empty, StringComparison.Ordinal)) return;
            string repairError = ScenarioStableIds.RepairSaved(new[] { resolvedPath });
            if (repairError != null) ShowNotification(new GUIContent(repairError));
            diskText = FileStore.ReadText(resolvedPath) ?? string.Empty;
            _textBuffer.ReloadFrom(diskText);
            UpdateUnsavedState();
            EditAsText.Field?.SetValueWithoutNotify(_textBuffer.Text ?? string.Empty);
        }
    }
}