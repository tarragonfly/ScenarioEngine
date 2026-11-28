using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    // The open text scenario's working copy: creating and closing it, recording edits and reparsing the script.
    public sealed partial class ScenarioEditorWindow
    {
        internal void RebuildTextDiagnostics()
        {
            Problems.Rebuild();
            EditAsText.RebuildInlineProblems();
        }

        internal void CreateTextBuffer()
        {
            if (_selectedEntry == null || _selectedEntry.SourceKind != ScenarioSourceKind.TextScenario || _textBuffer != null)
                return;
            TextAsset asset = _selectedEntry.Asset as TextAsset;
            if (asset == null) return;
            _textBuffer = CreateInstance<ScenarioTextEditBuffer>();
            _textBuffer.hideFlags = HideFlags.HideAndDontSave;
            _textBuffer.Load(FileStore.GetGuid(_selectedEntry.AssetPath), _selectedEntry.AssetPath,
                _selectedEntry.ScenarioId, asset.text);
            _textBuffer.Reparse(asset);
            // A clean buffer still needs semantic results so its missing-target and schema
            // errors stay visible instead of being hidden by selection.
            RefreshWorkingBufferSemantics();
            UpdateUnsavedState();
            UpdateRecoveryState();
        }

        internal void DisposeTextBuffer()
        {
            if (_textBuffer == null) return;
            StepInspector.CloseSerializedScenario();
            // A closed document must not be resurrected by Undo as an orphan unsaved buffer.
            Undo.ClearUndo(_textBuffer);
            DestroyImmediate(_textBuffer);
            _textBuffer = null;
            _parsePending = false;
            StepInspector.ForgetRejectedEdit();
            _recoveryAvailable = false;
            hasUnsavedChanges = false;
            if (_textEditorWindow != null) _textEditorWindow.SetUnsavedState(false, saveChangesMessage);
        }

        /// <summary>
        /// The single close decision. Every path that would replace, close, invalidate,
        /// or redirect a dirty buffer goes through here.
        /// </summary>
        internal bool TryCloseTextBuffer()
        {
            StepInspector.WriteFieldEdits();
            if (_textBuffer == null || !_textBuffer.IsDirty) return true;
            ParsePendingText();
            if (string.IsNullOrEmpty(FileStore.ResolvePath(_textBuffer.AssetGuid))) return ResolveMissingAsset();
            ScenarioBufferCloseChoice choice = ClosePrompt != null ? ClosePrompt() : PromptCloseDialog();
            switch (choice)
            {
                case ScenarioBufferCloseChoice.Cancel:
                    return false;
                case ScenarioBufferCloseChoice.Discard:
                    DiscardTextBuffer();
                    return true;
                default:
                    return SaveTextScenario();
            }
        }

        internal static ScenarioBufferCloseChoice PromptCloseDialog()
        {
            DialogResult choice = EditorDialog.DisplayComplexDecisionDialog("Unsaved Scenario Text",
                "Save changes to the current .scn file before changing scenarios?", "Save", "Discard", "Cancel");
            return choice switch
            {
                DialogResult.DefaultAction => ScenarioBufferCloseChoice.Save,
                DialogResult.AlternateAction => ScenarioBufferCloseChoice.Discard,
                _ => ScenarioBufferCloseChoice.Cancel,
            };
        }

        internal void DiscardTextBuffer()
        {
            if (_textBuffer == null) return;
            _textBuffer.ClearRecovery(RecoveryStore, out _);
            DisposeTextBuffer();
            UpdateRecoveryState();
            RefreshRecoveryBanner();
        }

        internal void UpdateUnsavedState()
        {
            bool dirty = _textBuffer != null && _textBuffer.IsDirty;
            UpdateSaveButtonState();
            hasUnsavedChanges = dirty;
            saveChangesMessage = "Save changes to the current .scn file?";
            if (_textEditorWindow != null) _textEditorWindow.RefreshUnsavedState();

            UpdateStatusLabel();
            TestPlay.UpdatePreviewSourceLabel();
        }

        internal void RecordTextEdit(string undoName)
        {
            if (_textBuffer != null) Undo.RegisterCompleteObjectUndo(_textBuffer, undoName);
        }

        internal void ScheduleParse()
        {
            _parsePending = true;
            VisualElement host = EditAsText.Field != null && EditAsText.Field.panel != null
                ? EditAsText.Field
                : rootVisualElement;
            _parseScheduled = ScenarioEditorElements.Debounce(host, _parseScheduled, FlushPendingParse, ParseDebounceMs);
            ScheduleRecoverySnapshot();
        }

        internal void ParsePendingText()
        {
            if (_flushingParse || _textBuffer == null) return;
            if (_parsePending || _textBuffer.Document == null) FlushPendingParse();
        }

        internal void FlushPendingParse()
        {
            if (_flushingParse) return;
            bool needsParse = _parsePending || _textBuffer != null && _textBuffer.Document == null;
            if (!needsParse) return;
            _flushingParse = true;
            try
            {
                _parsePending = false;
                // Prose edits update existing cards; command-count changes rebuild the list.
                SynchronizeTextCommands();
                RefreshWorkingBufferSemantics();
                RefreshCommandSummaries();
                RebuildTextDiagnostics();
                Links.Rebuild();
                Search.Rebuild();
                UpdateStatusLabel();
                if (_textEditorWindow != null) _textEditorWindow.RefreshChrome();
                PersistRecoverySnapshot(force: false);
            }
            finally
            {
                _flushingParse = false;
            }
        }

        /// <summary>
        /// Recomputes editor-only semantic results for the open working buffer using the
        /// project inputs cached at the last project refresh. Never touches the generated
        /// database and never rescans project assets.
        /// </summary>
        internal void RefreshWorkingBufferSemantics()
        {
            if (_textBuffer == null) return;
            ScenarioProjectInputs inputs = _index?.ValidationInputs ?? new ScenarioProjectInputs();
            IReadOnlyList<ScenarioReference> otherReferences = _index != null
                ? _index.GetReferencesExcludingSource(_textBuffer.ScenarioId)
                : (IReadOnlyList<ScenarioReference>)Array.Empty<ScenarioReference>();
            _textBuffer.WorkingValidation = ScenarioProjectValidator.ValidateWorkingBuffer(
                _textBuffer.ScenarioId,
                _textBuffer.AssetPath,
                _textBuffer.Commands,
                _textBuffer.Document?.Diagnostics,
                inputs,
                otherReferences);
        }

        internal void RefreshTextViews()
        {
            SynchronizeTextCommands();
            RefreshWorkingBufferSemantics();
            RebuildCommandArea();
            RebuildTextDiagnostics();
            Links.Rebuild();
            Search.Rebuild();
            UpdateStatusLabel();
            if (_textEditorWindow != null) _textEditorWindow.RefreshFromBuffer();
            PersistRecoverySnapshot(force: false);
        }

        internal void SynchronizeTextCommands()
        {
            if (_textBuffer == null || _selectedEntry == null) return;
            StepInspector.CloseSerializedScenario();
            StepInspector.ForgetRejectedEdit();
            _textBuffer.Reparse(_selectedEntry.Asset as TextAsset);
            if (EditAsText.Field != null && EditAsText.Field.value != _textBuffer.Text)
                EditAsText.Field.SetValueWithoutNotify(_textBuffer.Text);
            UpdateUnsavedState();
            if (_selectedCommandIndex >= _textBuffer.Commands.Count) _selectedCommandIndex = -1;
        }
    }
}