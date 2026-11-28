using System;
using System.Collections.Generic;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>Builds the Edit as Text window's contents: the script field, typing suggestions, the script's own problem list and the outside-change warning.</summary>
    internal sealed class ScenarioEditAsTextPanel
    {
        private readonly ScenarioEditorWindow _owner;
        private TextField _textSourceField;
        private ScrollView _completionList;
        private List<ScenarioCompletionItem> _textCompletions = new List<ScenarioCompletionItem>();
        private int _selectedCompletionIndex;
        private VisualElement _inlineTextDiagnostics;
        private int _pendingFocusLine;
        private int _pendingFocusColumn;

        internal TextField Field => _textSourceField;
        internal List<ScenarioCompletionItem> Completions => _textCompletions;
        internal int SelectedCompletionIndex => _selectedCompletionIndex;

        internal ScenarioEditAsTextPanel(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        /// <summary>Drops the Edit as Text window's controls once that window is closed or detached.</summary>
        internal void ForgetControls()
        {
            _textSourceField = null;
            _completionList = null;
            _inlineTextDiagnostics = null;
        }

        internal void ForgetPendingFocus()
        {
            _pendingFocusLine = 0;
            _pendingFocusColumn = 0;
        }

        internal void Build(ScenarioEditorWindow.ScenarioTextEditorWindow window)
        {
            _owner.CreateTextBuffer();
            VisualElement root = window.rootVisualElement;
            root.Clear();
            root.style.flexDirection = FlexDirection.Column;
            root.style.paddingLeft = 6f;
            root.style.paddingRight = 6f;
            root.style.paddingTop = 6f;
            root.style.paddingBottom = 6f;
            root.Add(BuildToolbar(window));

            window._conflictRow = new VisualElement();
            root.Add(window._conflictRow);
            RebuildConflictRow(window);

            TwoPaneSplitView editorSplit = new TwoPaneSplitView(1, 330f, TwoPaneSplitViewOrientation.Horizontal);
            editorSplit.style.flexGrow = 1f;
            editorSplit.style.minHeight = 0f;
            editorSplit.style.marginTop = 6f;
            root.Add(editorSplit);
            editorSplit.Add(BuildScriptField(window));
            editorSplit.Add(BuildSuggestionsAndProblems());

            RebuildCompletions();
            _owner.RebuildTextDiagnostics();
            window.RefreshChrome();
            if (_pendingFocusLine > 0)
            {
                int line = _pendingFocusLine;
                int column = _pendingFocusColumn;
                _pendingFocusLine = 0;
                _pendingFocusColumn = 0;
                FocusLine(line, column);
            }
        }

        private VisualElement BuildToolbar(ScenarioEditorWindow.ScenarioTextEditorWindow window)
        {
            VisualElement controls = new VisualElement();
            controls.style.flexDirection = FlexDirection.Row;
            controls.style.alignItems = Align.Center;
            Label sourceLabel = new Label(ScenarioEditorWindow.ShowTechnicalDetails ? _owner.SelectedEntry.AssetPath : _owner.SelectedEntry.ScenarioId);
            sourceLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            sourceLabel.style.flexGrow = 1f;
            controls.Add(sourceLabel);
            window._statusLabel = new Label();
            window._statusLabel.style.marginRight = 8f;
            controls.Add(window._statusLabel);
            window._saveButton = new Button(() =>
            {
                _owner.SaveTextScenario();
                window.RefreshFromBuffer();
            })
            { text = "Save Changes" };
            window._saveButton.tooltip = "Save this scenario.";
            controls.Add(window._saveButton);
            window._discardButton = new Button(() =>
            {
                _owner.DiscardTextChanges();
                window.RefreshFromBuffer();
            })
            { text = "Discard Unsaved Changes" };
            window._discardButton.tooltip = "Throw away edits made since the last save.";
            controls.Add(window._discardButton);
            controls.Add(new Button(_owner.OpenTextScenarioExternally) { text = "Open in External Editor" });
            return controls;
        }

        private TextField BuildScriptField(ScenarioEditorWindow.ScenarioTextEditorWindow window)
        {
            _textSourceField = new TextField { multiline = true };
            _textSourceField.style.flexGrow = 1f;
            _textSourceField.style.flexShrink = 1f;
            _textSourceField.style.minHeight = 200f;
            _textSourceField.style.minWidth = 0f;
            _textSourceField.style.width = Length.Percent(100f);
            _textSourceField.style.whiteSpace = WhiteSpace.Normal;
            _textSourceField.style.overflow = Overflow.Hidden;
            _textSourceField.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _textSourceField.value = _owner.TextBuffer.Text;
            _textSourceField.RegisterValueChangedCallback(evt =>
            {
                if (_owner.TextBuffer == null || string.Equals(_owner.TextBuffer.Text, evt.newValue, StringComparison.Ordinal)) return;
                _owner.RecordTextEdit("Edit Scenario Text");
                _owner.TextBuffer.ApplyText(evt.newValue);
                _owner.UpdateUnsavedState();
                _owner.ScheduleParse();
                RebuildCompletions();
                window.RefreshChrome();
            });
            _textSourceField.RegisterCallback<KeyUpEvent>(_ => RebuildCompletions());
            _textSourceField.RegisterCallback<KeyDownEvent>(HandleKeyDown, TrickleDown.TrickleDown);
            return _textSourceField;
        }

        private VisualElement BuildSuggestionsAndProblems()
        {
            VisualElement assistance = new VisualElement();
            assistance.style.flexDirection = FlexDirection.Column;
            assistance.style.minWidth = 240f;
            assistance.style.minHeight = 0f;
            Label completionHeader = new Label("Suggestions");
            completionHeader.tooltip = "Up/Down selects a suggestion. Tab accepts it. Enter inserts a new line.";
            completionHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            assistance.Add(completionHeader);
            _completionList = new ScrollView(ScrollViewMode.Vertical);
            _completionList.style.flexGrow = 2f;
            _completionList.style.minHeight = 180f;
            assistance.Add(_completionList);
            Label diagnosticsHeader = new Label("Problems");
            diagnosticsHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            diagnosticsHeader.style.marginTop = 8f;
            assistance.Add(diagnosticsHeader);
            _inlineTextDiagnostics = new ScrollView(ScrollViewMode.Vertical);
            _inlineTextDiagnostics.style.flexGrow = 1f;
            _inlineTextDiagnostics.style.minHeight = 120f;
            assistance.Add(_inlineTextDiagnostics);
            return assistance;
        }

        internal void RebuildConflictRow(ScenarioEditorWindow.ScenarioTextEditorWindow window)
        {
            if (window == null || window._conflictRow == null) return;
            window._conflictRow.Clear();
            if (_owner.TextBuffer == null || !_owner.TextBuffer.HasExternalConflict) return;
            window._conflictRow.Add(new HelpBox(
                "This file changed outside Unity while this window has unsaved edits. " +
                "Compare shows the original text, your edits in Unity, and the file edited outside Unity side by side.",
                HelpBoxMessageType.Warning));
            VisualElement actions = new VisualElement();
            actions.style.flexDirection = FlexDirection.Row;
            actions.Add(new Button(_owner.CompareExternalConflict) { text = "Compare" });
            actions.Add(new Button(() => _owner.ResolveConflictChoice(ScenarioBufferConflictChoice.OverwriteDisk))
                { text = "Save My Version", tooltip = "Replace the file with your edits in Unity." });
            actions.Add(new Button(() => _owner.ResolveConflictChoice(ScenarioBufferConflictChoice.ReloadDisk))
                { text = "Use File Version", tooltip = "Discard your unsaved edits and open the version saved in the file." });
            actions.Add(new Button(() => _owner.ResolveConflictChoice(ScenarioBufferConflictChoice.Cancel)) { text = "Cancel" });
            window._conflictRow.Add(actions);
        }

        /// <summary>The Edit as Text window's own problem list for the open script.</summary>
        internal void RebuildInlineProblems()
        {
            if (_owner.SelectedEntry == null || _owner.SelectedEntry.SourceKind != ScenarioSourceKind.TextScenario) return;
            if (_inlineTextDiagnostics == null) return;
            _inlineTextDiagnostics.Clear();
            ScenarioTextEditBuffer buffer = _owner.TextBuffer;
            IReadOnlyList<ScenarioDiagnostic> diagnostics = (buffer != null ? buffer.Document?.Diagnostics : null) ??
                                                           Array.Empty<ScenarioDiagnostic>();
            for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Count; diagnosticIndex++)
            {
                ScenarioDiagnostic diagnostic = diagnostics[diagnosticIndex];
                Button inline = new Button(() => FocusLine(diagnostic.Line, diagnostic.StartColumn))
                {
                    text = ScenarioEditorWindow.ShowTechnicalDetails
                        ? $"Line {diagnostic.Line}, column {diagnostic.StartColumn}: {diagnostic.Message} [{diagnostic.Code}]"
                        : $"Line {diagnostic.Line}: {diagnostic.Message}",
                };
                inline.style.whiteSpace = WhiteSpace.Normal;
                inline.style.unityTextAlign = TextAnchor.MiddleLeft;
                inline.style.color = diagnostic.Severity == ScenarioDiagnosticSeverity.Error
                    ? ScenarioEditorElements.ErrorTextColor
                    : ScenarioEditorElements.WarningTextColor;
                _inlineTextDiagnostics.Add(inline);
            }

            if (diagnostics.Count == 0) _inlineTextDiagnostics.Add(new Label("No problems found."));
        }

        internal void RebuildCompletions()
        {
            if (_completionList == null || _textSourceField == null || _owner.TextBuffer == null) return;
            _completionList.Clear();
            _textCompletions = ScenarioCompletionService.GetCompletions(_owner.TextBuffer.Text,
                _textSourceField.cursorIndex);
            _selectedCompletionIndex = Math.Max(0, Math.Min(_selectedCompletionIndex, _textCompletions.Count - 1));
            for (int completionIndex = 0; completionIndex < _textCompletions.Count; completionIndex++)
            {
                ScenarioCompletionItem completion = _textCompletions[completionIndex];
                Button button = new Button(() => InsertCompletion(completion))
                {
                    text = string.IsNullOrWhiteSpace(completion.Detail)
                        ? completion.Label
                        : $"{completion.Label} - {completion.Detail}",
                };
                button.style.whiteSpace = WhiteSpace.Normal;
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                if (completionIndex == _selectedCompletionIndex)
                    button.style.backgroundColor = new Color(0.2f, 0.38f, 0.58f);
                _completionList.Add(button);
            }

            if (_textCompletions.Count == 0)
                _completionList.Add(new Label("Suggestions appear while typing a character name, an @ step, or a setting such as target: or condition:."));
        }

        internal void HandleKeyDown(KeyDownEvent evt)
        {
            if (_textCompletions.Count == 0) return;
            if (evt.keyCode == KeyCode.DownArrow)
                _selectedCompletionIndex = (_selectedCompletionIndex + 1) % _textCompletions.Count;
            else if (evt.keyCode == KeyCode.UpArrow)
                _selectedCompletionIndex = (_selectedCompletionIndex + _textCompletions.Count - 1) %
                                           _textCompletions.Count;
            else if (evt.keyCode == KeyCode.Tab && evt.modifiers == EventModifiers.None)
            {
                InsertCompletion(_textCompletions[_selectedCompletionIndex]);
                evt.StopImmediatePropagation();
                return;
            }
            else
                return;

            evt.StopImmediatePropagation();
            RebuildCompletions();
        }

        internal void InsertCompletion(ScenarioCompletionItem completion)
        {
            if (_owner.TextBuffer == null || _textSourceField == null) return;
            int start = Math.Max(0, Math.Min(completion.ReplacementStart, _owner.TextBuffer.Text.Length));
            int length = Math.Max(0, Math.Min(completion.ReplacementLength, _owner.TextBuffer.Text.Length - start));
            _owner.RecordTextEdit("Insert Scenario Completion");
            _owner.TextBuffer.ApplyText(_owner.TextBuffer.Text.Remove(start, length).Insert(start, completion.InsertText));
            _owner.UpdateUnsavedState();
            _textSourceField.SetValueWithoutNotify(_owner.TextBuffer.Text);
            _textSourceField.cursorIndex = start + completion.InsertText.Length;
            _textSourceField.selectIndex = _textSourceField.cursorIndex;
            _textSourceField.Focus();
            _owner.ScheduleParse();
            _owner.RebuildTextDiagnostics();
            RebuildCompletions();
        }

        internal void FocusLine(int line, int column = 0)
        {
            if (line <= 0) return;
            if (_textSourceField == null || _owner.TextBuffer == null)
            {
                // Only a text buffer can ever host the source field; never defer across scenarios.
                if (_owner.TextBuffer != null)
                {
                    _pendingFocusLine = line;
                    _pendingFocusColumn = column;
                }

                return;
            }

            string text = _owner.TextBuffer.Text ?? string.Empty;
            int lineStart = 0;
            int currentLine = 1;
            while (lineStart < text.Length && currentLine < line)
            {
                if (text[lineStart] == '\n') currentLine++;
                lineStart++;
            }

            // Clamp the column to the requested line so it can never spill into later lines.
            int lineEnd = lineStart;
            while (lineEnd < text.Length && text[lineEnd] != '\n') lineEnd++;
            int lineContentEnd = lineEnd;
            if (lineContentEnd > lineStart && text[lineContentEnd - 1] == '\r') lineContentEnd--;
            int offset = column > 1
                ? Math.Min(lineContentEnd, lineStart + column - 1)
                : lineStart;
            _textSourceField.Focus();
            _textSourceField.cursorIndex = offset;
            _textSourceField.selectIndex = offset;
        }
    }
}