using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    // Recovery copies of unsaved text: writing them, the recovery banner, and restoring, comparing or discarding a copy.
    public sealed partial class ScenarioEditorWindow
    {
        internal void BuildRecoveryBanner()
        {
            _recoveryBanner = new VisualElement();
            _recoveryBanner.style.marginTop = 4f;
            _recoveryBanner.style.display = DisplayStyle.None;
            rootVisualElement.Add(_recoveryBanner);
        }

        internal void ScheduleRecoverySnapshot()
        {
            VisualElement host = EditAsText.Field != null && EditAsText.Field.panel != null
                ? EditAsText.Field
                : rootVisualElement;
            _recoveryScheduled = ScenarioEditorElements.Debounce(host, _recoveryScheduled, () => PersistRecoverySnapshot(force: false), RecoveryDebounceMs);
        }

        internal void PersistRecoverySnapshot(bool force)
        {
            if (_textBuffer == null || !_textBuffer.IsDirty) return;
            if (!force && _parsePending) return;
            if (!_textBuffer.PersistRecovery(RecoveryStore, out string error))
            {
                // Never report successful recovery persistence when the write failed.
                Debug.LogWarning($"[ScenarioEditorWindow] Could not back up your unsaved changes. Save the scenario to keep your work. Details: {error}");
                UpdateStatusLabel();
                return;
            }

            _recoveryAvailable = true;
            UpdateStatusLabel();
            RefreshRecoveryBanner();
        }

        internal void UpdateRecoveryState()
        {
            _recoveryAvailable = false;
            if (_textBuffer != null && !string.IsNullOrEmpty(_textBuffer.AssetGuid))
                _recoveryAvailable = RecoveryStore.Load(_textBuffer.AssetGuid) != null;
            if (!_recoveryAvailable && RecoveryStore.LoadAll().Count > 0) _recoveryAvailable = true;
            UpdateStatusLabel();
        }

        internal void RefreshRecoveryBanner()
        {
            if (_recoveryBanner == null) return;
            _recoveryBanner.Clear();
            List<ScenarioRecoverySnapshot> snapshots = RecoveryStore.LoadAll();
            if (snapshots.Count == 0)
            {
                _recoveryBanner.style.display = DisplayStyle.None;
                return;
            }

            _recoveryBanner.style.display = DisplayStyle.Flex;
            _recoveryBanner.Add(new HelpBox(
                $"Unsaved edits from an earlier session were kept for {snapshots.Count} scenario(s). " +
                "Restore reopens them without changing the saved file. The copy is kept until you save or discard.",
                HelpBoxMessageType.Info));
            for (int snapshotIndex = 0; snapshotIndex < snapshots.Count; snapshotIndex++)
            {
                ScenarioRecoverySnapshot snapshot = snapshots[snapshotIndex];
                ScenarioRecoverySnapshot captured = snapshot;
                VisualElement row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                string where = ShowTechnicalDetails ? $" ({snapshot.LastPath})" : string.Empty;
                Label label = new Label($"{snapshot.ScenarioId}{where}, {snapshot.Timestamp.ToLocalTime():g}");
                label.style.flexGrow = 1f;
                label.style.whiteSpace = WhiteSpace.Normal;
                row.Add(label);
                row.Add(new Button(() => RestoreRecovery(captured)) { text = "Restore" });
                row.Add(new Button(() => CompareRecovery(captured)) { text = "Compare" });
                row.Add(new Button(() => DiscardRecovery(captured)) { text = "Discard" });
                _recoveryBanner.Add(row);
            }
        }

        /// <summary>
        /// Restores a snapshot as unsaved work. Identity comes from the snapshot GUID, and the
        /// stored baseline hash is compared against the current saved text first: a mismatch
        /// is shown as a recovery-versus-disk conflict instead of silently treating the
        /// current disk text as the original baseline. The snapshot survives until the choice
        /// succeeds.
        /// </summary>
        internal void RestoreRecovery(ScenarioRecoverySnapshot snapshot)
        {
            if (snapshot == null) return;
            if (_textBuffer != null && _textBuffer.IsDirty && !TryCloseTextBuffer()) return;
            if (!ConfirmRestoreOverChangedFile(snapshot)) return;

            string resolvedPath = FileStore.ResolvePath(snapshot.AssetGuid);
            if (!string.IsNullOrEmpty(snapshot.AssetGuid) && !string.IsNullOrEmpty(resolvedPath))
            {
                RestoreRecoveryIntoScenarioFile(snapshot, resolvedPath);
                return;
            }

            RestoreRecoveryForMissingFile(snapshot);
        }

        /// <summary>
        /// Asks before restoring edits whose saved file changed since they were backed up.
        /// Returns false when the writer cancels or discards the recovery copy instead.
        /// </summary>
        private bool ConfirmRestoreOverChangedFile(ScenarioRecoverySnapshot snapshot)
        {
            ScenarioRecoveryBaselineState baselineState = ScenarioTextEditBuffer.CompareBaseline(snapshot, FileStore,
                out _);
            if (baselineState != ScenarioRecoveryBaselineState.SavedChanged) return true;
            ScenarioRecoveryDivergenceChoice choice = RecoveryDivergencePrompt != null
                ? RecoveryDivergencePrompt()
                : PromptRecoveryDivergenceDialog();
            switch (choice)
            {
                case ScenarioRecoveryDivergenceChoice.Cancel:
                    return false;
                case ScenarioRecoveryDivergenceChoice.DiscardRecovery:
                    DiscardRecovery(snapshot);
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>Opens the snapshot's own scenario file and puts the recovered text in it as unsaved changes.</summary>
        private void RestoreRecoveryIntoScenarioFile(ScenarioRecoverySnapshot snapshot, string resolvedPath)
        {
            // The restored buffer must be the snapshot's exact asset, never a same-named one.
            bool sameAsset = _textBuffer != null &&
                             string.Equals(_textBuffer.AssetGuid, snapshot.AssetGuid, StringComparison.Ordinal);
            if (!sameAsset && !SelectRecoveredScenario(resolvedPath)) return;

            CreateTextBuffer();
            if (_textBuffer == null ||
                !string.Equals(_textBuffer.AssetGuid, snapshot.AssetGuid, StringComparison.Ordinal))
            {
                ShowNotification(new GUIContent(
                    "The recovered scenario could not be opened. Your recovery copy has been kept."));
                return;
            }

            RecordTextEdit("Restore Scenario Recovery");
            _textBuffer.RestoreSnapshot(snapshot);
            _textBuffer.OwnsRecovery = true;
            _parsePending = true;
            FlushPendingParse();
            if (!_textBuffer.PersistRecovery(RecoveryStore, out string persistError))
                Debug.LogWarning($"[ScenarioEditorWindow] Could not update the recovery copy. Your recovered text is still open; save it to keep your work. Details: {persistError}");
            _recoveryAvailable = true;
            UpdateUnsavedState();
            EditAsText.Field?.SetValueWithoutNotify(_textBuffer.Text ?? string.Empty);
            RefreshRecoveryBanner();
        }

        /// <summary>Selects the listed scenario at the recovered file's path; false when it is not in the scenario list.</summary>
        private bool SelectRecoveredScenario(string resolvedPath)
        {
            ScenarioProjectIndexEntry entry = FindEntryByAssetPath(resolvedPath);
            if (entry == null)
            {
                // Never fall back to a scenario-ID lookup: a replacement asset that
                // reused the name must not receive this snapshot.
                ShowNotification(new GUIContent(
                    "This scenario is not in the scenario list. Refresh the project and try again. Your recovery copy has been kept."));
                RefreshWorkspace();
                return false;
            }

            StepInspector.CloseSerializedScenario();
            DisposeTextBuffer();
            SetSelectedEntry(entry);
            return true;
        }

        /// <summary>
        /// The GUID is gone: never reattach the snapshot to a reused scenario ID.
        /// Open it as an orphan buffer and run the missing-asset decision (Save As, Discard, Cancel).
        /// </summary>
        private void RestoreRecoveryForMissingFile(ScenarioRecoverySnapshot snapshot)
        {
            StepInspector.CloseSerializedScenario();
            DisposeTextBuffer();
            _selectedEntry = null;
            _selectedScenarioId = snapshot.ScenarioId;
            _selectedCommandIndex = -1;
            _textBuffer = CreateInstance<ScenarioTextEditBuffer>();
            _textBuffer.hideFlags = HideFlags.HideAndDontSave;
            _textBuffer.Load(snapshot.AssetGuid, snapshot.LastPath, snapshot.ScenarioId, string.Empty);
            _textBuffer.RestoreSnapshot(snapshot);
            _textBuffer.OwnsRecovery = true;
            _textBuffer.Reparse();
            if (!_textBuffer.PersistRecovery(RecoveryStore, out string orphanPersistError))
                Debug.LogWarning($"[ScenarioEditorWindow] Could not update the recovery copy. Use Save As to keep your recovered text in a new file. Details: {orphanPersistError}");
            _recoveryAvailable = true;
            UpdateUnsavedState();
            ResolveMissingAsset();
            RefreshWorkspace();
        }

        internal static ScenarioRecoveryDivergenceChoice PromptRecoveryDivergenceDialog()
        {
            return AskThreeWay("The File Changed Since Recovery Was Saved",
                "The scenario file has changed since these edits were backed up. The earlier saved version is not available for comparison.\n\n" +
                "Restore opens the recovered text as unsaved changes. It will not replace the file until you save.",
                "Open Recovered Edits", ScenarioRecoveryDivergenceChoice.RestoreOverChangedFile, "Discard Recovery", ScenarioRecoveryDivergenceChoice.DiscardRecovery, ScenarioRecoveryDivergenceChoice.Cancel);
        }

        /// <summary>
        /// Resolves the saved text for a snapshot by GUID, never by scenario ID, so an orphan
        /// snapshot is never compared against a replacement asset that reused the name.
        /// </summary>
        internal void CompareRecovery(ScenarioRecoverySnapshot snapshot)
        {
            if (snapshot == null) return;
            ScenarioRecoveryBaselineState state = ScenarioTextEditBuffer.CompareBaseline(snapshot, FileStore,
                out string savedText);
            string baselineLabel;
            string baselineText;
            switch (state)
            {
                case ScenarioRecoveryBaselineState.MatchesSaved:
                    baselineLabel = "Original saved version";
                    baselineText = "The file has not changed since these edits were backed up.";
                    break;
                case ScenarioRecoveryBaselineState.SavedChanged:
                    baselineLabel = "Original version unavailable";
                    baselineText = "The file has changed since these edits were backed up.\n" +
                                   "The earlier saved text was not kept. Compare your recovered edits with the file saved now.";
                    break;
                case ScenarioRecoveryBaselineState.SavedMissing:
                    baselineLabel = "Original file missing";
                    baselineText = "The original scenario file could not be found. You can recover these edits and use Save As to keep them in a new file.";
                    break;
                default:
                    baselineLabel = "Original version unknown";
                    baselineText = "We could not check whether the file has changed. Compare the text before restoring.";
                    break;
            }

            string savedLabel = state == ScenarioRecoveryBaselineState.MatchesSaved
                ? "Saved file (unchanged)"
                : "File saved now";
            ScenarioTextCompareWindow.Open("Compare Recovery",
                baselineLabel, baselineText,
                "Recovery (unsaved)", snapshot.CurrentText,
                savedLabel, savedText ?? string.Empty);
        }

        internal void DiscardRecovery(ScenarioRecoverySnapshot snapshot)
        {
            if (snapshot == null) return;
            RecoveryStore.Remove(snapshot.AssetGuid);
            if (_textBuffer != null && string.Equals(_textBuffer.AssetGuid, snapshot.AssetGuid, StringComparison.Ordinal))
            {
                _textBuffer.OwnsRecovery = false;
                _recoveryAvailable = false;
            }
            RefreshRecoveryBanner();
            UpdateStatusLabel();
        }
    }
}