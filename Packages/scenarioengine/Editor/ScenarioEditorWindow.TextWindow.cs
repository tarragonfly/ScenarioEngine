using System.IO;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    // The separate Edit as Text window: opening, closing and detaching it, and opening the file in an external editor.
    public sealed partial class ScenarioEditorWindow
    {
        internal void OpenTextEditor()
        {
            if (_selectedEntry == null || _selectedEntry.SourceKind != ScenarioSourceKind.TextScenario) return;
            CreateTextBuffer();
            if (_textEditorWindow != null)
            {
                _textEditorWindow.RefreshFromBuffer();
                _textEditorWindow.Show();
                _textEditorWindow.Focus();
                return;
            }

            _textEditorWindow = ScenarioTextEditorWindow.OpenFor(this);
        }

        // What OpenTextEditor wires up, without ShowUtility. Edit Mode tests use it, since they have no native window host.
        internal void AttachTextEditor(ScenarioTextEditorWindow window)
        {
            window._owner = this;
            _textEditorWindow = window;
        }

        internal void CloseTextEditor()
        {
            if (_textEditorWindow == null) return;
            ScenarioTextEditorWindow window = _textEditorWindow;
            DetachTextEditor(window);
            window.Close();
        }

        /// <summary>
        /// Detaches the source window ahead of a programmatic close. Unity's Close() never
        /// prompts and cannot be aborted, and every internal close path runs the close
        /// decision first, so the unsaved flag is cleared to keep Close() free of save or
        /// discard side effects. User closes keep the flag and run the decision instead.
        /// </summary>
        internal void DetachTextEditor(ScenarioTextEditorWindow window)
        {
            if (window == null) return;
            window.SetUnsavedState(false, saveChangesMessage);
            if (_textEditorWindow == window) _textEditorWindow = null;
            EditAsText.ForgetControls();
        }

        internal void OpenTextScenarioExternally()
        {
            if (_selectedEntry == null || _selectedEntry.SourceKind != ScenarioSourceKind.TextScenario) return;
            CreateTextBuffer();
            if (_textBuffer != null && _textBuffer.IsDirty)
            {
                int choice = EditorUtility.DisplayDialogComplex("Unsaved Scenario Changes",
                    "Save the current source changes before opening the file in its Windows default application?",
                    "Save And Open", "Open Saved File", "Cancel");
                if (choice == 2) return;
                if (choice == 0)
                {
                    SaveTextScenario();
                    if (_textBuffer != null && _textBuffer.IsDirty) return;
                }
            }

            string path = (_textBuffer != null ? _textBuffer.AssetPath : null) ?? _selectedEntry.AssetPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                ShowNotification(new GUIContent("The selected .scn file no longer exists."));
                return;
            }

            EditorUtility.OpenWithDefaultApp(Path.GetFullPath(path));
        }

        internal sealed class ScenarioTextEditorWindow : EditorWindow
        {
            internal ScenarioEditorWindow _owner;
            internal Button _saveButton;
            internal Button _discardButton;
            internal Label _statusLabel;
            internal VisualElement _conflictRow;

            public static ScenarioTextEditorWindow OpenFor(ScenarioEditorWindow owner)
            {
                ScenarioTextEditorWindow window = CreateInstance<ScenarioTextEditorWindow>();
                window._owner = owner;
                window.titleContent = new GUIContent($"Scenario Source: {owner._selectedScenarioId}");
                window.minSize = new Vector2(760f, 520f);
                float width = Mathf.Max(900f, owner.position.width * 0.65f);
                float height = Mathf.Max(620f, owner.position.height * 0.75f);
                window.position = new Rect(owner.position.x + 60f, owner.position.y + 60f, width, height);
                window.ShowUtility();
                // CreateGUI can set the flag before Unity attaches the native host.
                // Reapply it after ShowUtility so an already-dirty buffer gets a close prompt.
                window.hasUnsavedChanges = false;
                window.RefreshChrome();
                window.Focus();
                return window;
            }

            /// <summary>Sets native prompt flags, including for a deliberate programmatic close.</summary>
            internal void SetUnsavedState(bool dirty, string message)
            {
                hasUnsavedChanges = dirty;
                saveChangesMessage = message;
            }

            internal void RefreshUnsavedState()
            {
                if (_owner == null)
                {
                    SetUnsavedState(false, null);
                    return;
                }

                ScenarioTextEditBuffer buffer = _owner._textBuffer;
                bool dirty = buffer != null && buffer.IsDirty;
                SetUnsavedState(dirty, _owner.saveChangesMessage);
            }

            /// <summary>
            /// Unity calls this from the user close dialog. Failed writes/imports keep this
            /// window open until source saving and import complete.
            /// </summary>
            public override void SaveChanges()
            {
                if (_owner != null) _owner.SaveTextScenario();
                RefreshChrome();
                if (hasUnsavedChanges) return;
                base.SaveChanges();
            }

            /// <summary>
            /// Choosing not to save from the user close dialog discards the unsaved text and
            /// its recovery snapshot, and leaves the parent workspace open on the saved content.
            /// </summary>
            public override void DiscardChanges()
            {
                if (_owner != null && _owner._textBuffer != null && _owner._textBuffer.IsDirty) _owner.DiscardTextChanges();
                base.DiscardChanges();
            }

            public void CreateGUI()
            {
                if (_owner == null)
                {
                    Close();
                    return;
                }

                _owner.EditAsText.Build(this);
            }

            public void RefreshFromBuffer()
            {
                if (_owner == null || _owner._textBuffer == null) return;
                _owner.EditAsText.Field?.SetValueWithoutNotify(_owner._textBuffer.Text);
                _owner.RebuildTextDiagnostics();
                _owner.EditAsText.RebuildCompletions();
                _owner.EditAsText.RebuildConflictRow(this);
                RefreshChrome();
            }

            public void RefreshChrome()
            {
                if (_owner == null) return;
                RefreshUnsavedState();
                if (_statusLabel == null) return;
                bool dirty = _owner._textBuffer != null && _owner._textBuffer.IsDirty;
                _saveButton?.SetEnabled(hasUnsavedChanges);
                _discardButton?.SetEnabled(dirty);
                string badges = _owner.BuildStateBadges();
                _statusLabel.text = string.IsNullOrEmpty(badges) ? "Saved" : badges;
                if (_owner._textBuffer != null && _owner._textBuffer.HasExternalConflict)
                    _statusLabel.style.color = new Color(1f, 0.55f, 0.25f);
                else if (_owner._textBuffer != null && _owner._textBuffer.HasErrors)
                    _statusLabel.style.color = new Color(1f, 0.42f, 0.42f);
                else if (dirty)
                    _statusLabel.style.color = new Color(1f, 0.78f, 0.3f);
                else
                    _statusLabel.style.color = StyleKeyword.Null;
            }

            private void OnDisable()
            {
                if (_owner == null || _owner._textEditorWindow != this) return;
                _owner._textEditorWindow = null;
                _owner.EditAsText.ForgetControls();
                // Closing the source window restores project diagnostics for the selection.
                if (_owner.Problems.List != null) _owner.Problems.Rebuild();
            }
        }
    }
}