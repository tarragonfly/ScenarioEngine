using System;
using System.Collections.Generic;

using Cysharp.Threading.Tasks;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    internal sealed class ScenarioTestPlayTab
    {
        private readonly ScenarioEditorWindow _owner;
        private ScrollView _traceList;
        private VisualElement _overrideList;
        private VisualElement _previewDecisionList;
        private Label _previewSourceLabel;
        private string _overrideKey = string.Empty;
        private string _overrideValue = string.Empty;
        private PopupField<string> _overrideKeyField;
        private TextField _overrideValueField;
        private IntegerField _previewRandomSeedField;
        private Button _captureSaveButton;
        private Button _restoreSaveButton;
        private Label _testSaveStatusLabel;

        private const string TestSaveSessionKey = "ScenarioEngine.TestPlay.CapturedSave";

        internal ScenarioTestPlayTab(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        internal void Build(VisualElement parent)
        {
            AddStartControls(parent);
            AddTestSaveControls(parent);
            AddTestChoices(parent);
            AddTestVariables(parent);
            AddRandomSeed(parent);

            parent.Add(ScenarioEditorElements.CreateSectionHeader("Playback Log"));
            _traceList = new ScrollView();
            _traceList.AddToClassList("scenario-editor__playback-log");
            parent.Add(_traceList);
        }

        private void AddStartControls(VisualElement parent)
        {
            Button testButton = new Button(PlayFromSelectedCommand) { text = "Test From Selected Step" };
            testButton.AddToClassList("scenario-editor__primary-button");
            testButton.tooltip = "Play this scenario in a test scene, starting at the selected step.";
            parent.Add(testButton);
            _previewSourceLabel = new Label();
            _previewSourceLabel.AddToClassList("scenario-editor__hint");
            parent.Add(_previewSourceLabel);

            RadioButtonGroup startMode = new RadioButtonGroup("How to start", new List<string>
            {
                "Start right here (earlier steps are skipped)",
                "Play from the beginning up to here",
            })
            {
                value = (int)_owner.PreviewStartMode,
            };
            startMode.AddToClassList("scenario-editor__start-mode");
            startMode.tooltip = "Start right here is fastest. Play from the beginning runs earlier steps first so " +
                                "variables and choices are set up the way a player would reach this point.";
            startMode.RegisterValueChangedCallback(change =>
            {
                _owner.PreviewStartMode = change.newValue == 1
                    ? ScenarioPreviewStartMode.ReplaySetupToSelection
                    : ScenarioPreviewStartMode.StartCleanAtSelection;
            });
            parent.Add(startMode);
        }

        private void AddTestSaveControls(VisualElement parent)
        {
            parent.Add(ScenarioEditorElements.CreateSectionHeader("Test Save"));
            Label hint = new Label("Capture a save while a test plays. Edit and save the scenario, test again, then restore the save to see where it lands. Moved steps go to the Console right away and are listed here when the restored test ends.");
            hint.AddToClassList("scenario-editor__hint");
            parent.Add(hint);

            VisualElement row = new VisualElement();
            row.AddToClassList("scenario-editor__row");
            _captureSaveButton = new Button(() => CaptureTestSaveAsync().Forget()) { text = "Capture Save" };
            _captureSaveButton.tooltip = "Save the running test at the current dialogue line or choice.";
            row.Add(_captureSaveButton);
            _restoreSaveButton = new Button(() => RestoreTestSaveAsync().Forget()) { text = "Restore Save" };
            _restoreSaveButton.tooltip = "Load the captured save into the running test, using the scenarios as they are saved now.";
            row.Add(_restoreSaveButton);
            parent.Add(row);

            _testSaveStatusLabel = new Label();
            _testSaveStatusLabel.AddToClassList("scenario-editor__hint");
            parent.Add(_testSaveStatusLabel);
            UpdateTestSaveButtons();
        }

        private void UpdateTestSaveButtons()
        {
            ScenarioRunner runner = ScenarioRuntimeTraceBridge.Runner;
            bool isPlaying = EditorApplication.isPlaying && runner != null;
            _captureSaveButton?.SetEnabled(isPlaying && runner.IsRunning);
            _restoreSaveButton?.SetEnabled(isPlaying && !string.IsNullOrEmpty(SessionState.GetString(TestSaveSessionKey, null)));
        }

        private async UniTaskVoid CaptureTestSaveAsync()
        {
            ScenarioRunner runner = ScenarioRuntimeTraceBridge.Runner;
            if (runner == null) return;
            ScenarioStateCaptureResult capture = await runner.CaptureStateAsync();
            if (capture.Status != ScenarioCaptureStatus.Captured)
            {
                _testSaveStatusLabel.text = capture.Message;
                return;
            }

            SessionState.SetString(TestSaveSessionKey, capture.State.ToJson());
            ScenarioFrame top = capture.State.CallStack[capture.State.CallStack.Count - 1];
            _testSaveStatusLabel.text = $"Captured a save at '{top.ScenarioId}' step {top.CommandIndex + 1}.";
            UpdateTestSaveButtons();
        }

        private async UniTaskVoid RestoreTestSaveAsync()
        {
            ScenarioRunner runner = ScenarioRuntimeTraceBridge.Runner;
            string json = SessionState.GetString(TestSaveSessionKey, null);
            if (runner == null || string.IsNullOrEmpty(json)) return;
            if (!SequencerState.TryReadJson(json, out SequencerState savedState, out string readError))
            {
                _testSaveStatusLabel.text = readError;
                return;
            }

            _testSaveStatusLabel.text = "Restored the captured save. Moved steps are in the Console and are listed here when the restored test ends.";
            ScenarioRunResult result = await runner.RestoreStateAsync(savedState,
                new ScenarioRunOptions { AllowMissingCharacterStage = true });
            if (_testSaveStatusLabel == null) return;
            List<string> lines = new List<string> { $"Restore ended: {result.Status}. {result.Message}" };
            foreach (ScenarioMovedFrame moved in result.MovedFrames) lines.Add(moved.ToString());
            if (result.MovedFrames.Count == 0) lines.Add("Every saved step was found where it was saved.");
            _testSaveStatusLabel.text = string.Join("\n", lines);
        }

        private void AddTestChoices(VisualElement parent)
        {
            parent.Add(ScenarioEditorElements.CreateSectionHeader("Choices for Test Runs"));
            _previewDecisionList = new VisualElement();
            parent.Add(_previewDecisionList);
            Button forgetChoicesButton = new Button(() =>
            {
                ScenarioTextEditBuffer buffer = _owner.TextBuffer;
                ScenarioPreviewSettings.SetDecisions(_owner.SelectedEntry?.ScenarioId, buffer != null && buffer.IsDirty,
                    new List<ScenarioPreviewDecision>());
                Rebuild();
            }) { text = "Forget Test Choices" };
            forgetChoicesButton.tooltip = "Forget the options picked for earlier choices in test runs of this scenario.";
            parent.Add(forgetChoicesButton);
        }

        private void AddTestVariables(VisualElement parent)
        {
            parent.Add(ScenarioEditorElements.CreateSectionHeader("Test Variables"));
            Label variablesHint = new Label("Change variables for test runs only. The game's starting values stay the same.");
            variablesHint.AddToClassList("scenario-editor__hint");
            parent.Add(variablesHint);
            _overrideList = new VisualElement();
            parent.Add(_overrideList);

            VisualElement addRow = new VisualElement();
            addRow.AddToClassList("scenario-editor__row");
            _overrideKeyField = new PopupField<string>();
            _overrideKeyField.AddToClassList("scenario-editor__variable-picker");
            _overrideKeyField.tooltip = "Variable to change for test runs.";
            _overrideKeyField.formatListItemCallback = FormatVariableChoice;
            _overrideKeyField.formatSelectedValueCallback = key => string.IsNullOrEmpty(key) ? "Pick a variable" : key;
            _overrideKeyField.RegisterValueChangedCallback(evt =>
            {
                _overrideKey = evt.newValue ?? string.Empty;
                UpdateOverrideValueHint();
            });
            addRow.Add(_overrideKeyField);
            _overrideValueField = new TextField { value = _overrideValue };
            _overrideValueField.AddToClassList("scenario-editor__grow");
            _overrideValueField.RegisterValueChangedCallback(evt => _overrideValue = evt.newValue);
            addRow.Add(_overrideValueField);
            addRow.Add(new Button(AddPreviewOverride) { text = "Set" });
            parent.Add(addRow);
            Button resetButton = new Button(ClearPreviewOverrides) { text = "Reset Variables" };
            resetButton.tooltip = "Remove all test variable changes. Choices picked for test runs are kept.";
            parent.Add(resetButton);
            UpdateOverrideValueHint();
        }

        private void AddRandomSeed(VisualElement parent)
        {
            parent.Add(ScenarioEditorElements.CreateSectionHeader("Random Rolls"));
            Label randomHint = new Label("random() in test runs starts from this number, so testing again rolls the same values. Change it to try other rolls.");
            randomHint.AddToClassList("scenario-editor__hint");
            parent.Add(randomHint);
            _previewRandomSeedField = new IntegerField("Seed");
            _previewRandomSeedField.tooltip = "Any whole number from 0 up. Changing it makes choices picked for Play from the beginning out of date.";
            _previewRandomSeedField.RegisterValueChangedCallback(change =>
            {
                if (string.IsNullOrEmpty(_owner.SelectedEntry?.ScenarioId)) return;
                int seed = Math.Max(0, change.newValue);
                if (seed != change.newValue) _previewRandomSeedField.SetValueWithoutNotify(seed);
                ScenarioPreviewSettings.SetRandomSeed(_owner.SelectedEntry.ScenarioId, (uint)seed);
            });
            parent.Add(_previewRandomSeedField);
        }

        private VariableType? GetTestVariableType(string key) => _owner.Index?.ValidationInputs.GetVariableType(key);

        private string FormatVariableChoice(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            VariableType? type = GetTestVariableType(key);
            if (type == null) return key;
            bool fromScripts = !_owner.Index.ValidationInputs.Variables.ContainsKey(key);
            return $"{key} ({DescribeVariableType(type.Value)}{(fromScripts ? ", from scripts" : string.Empty)})";
        }

        private void UpdateOverrideValueHint()
        {
            if (_overrideValueField == null) return;
            VariableType? type = string.IsNullOrEmpty(_overrideKey) ? null : GetTestVariableType(_overrideKey);
            string hint = type != null ? DescribeVariableType(type.Value) : "value";
            _overrideValueField.textEdition.placeholder = hint;
            _overrideValueField.tooltip = $"Test value ({hint}).";
        }

        internal static string DescribeVariableType(VariableType type)
        {
            switch (type)
            {
                case VariableType.Bool: return "true or false";
                case VariableType.Int: return "whole number";
                case VariableType.Float: return "number";
                case VariableType.String: return "text";
                default: return type.ToString();
            }
        }

        internal void UpdatePreviewSourceLabel()
        {
            if (_previewSourceLabel == null) return;
            if (_owner.SelectedEntry == null)
            {
                _previewSourceLabel.text = "Pick a scenario on the left to test it.";
                return;
            }

            if (_owner.TextBuffer == null || !_owner.TextBuffer.IsDirty)
                _previewSourceLabel.text = "Tests use the saved scenario.";
            else if (_owner.TextBuffer.HasErrors)
                _previewSourceLabel.text = "Fix the errors in this scenario (see Problems) before testing.";
            else
                _previewSourceLabel.text = "Tests use your unsaved changes to this scenario. Other scenarios use their saved versions.";
        }

        internal void Rebuild()
        {
            if (_traceList == null || _overrideList == null) return;
            UpdateTestSaveButtons();
            _traceList.Clear();
            bool showTechnicalDetails = ScenarioEditorWindow.ShowTechnicalDetails;
            IReadOnlyList<ScenarioTraceEvent> events = ScenarioRuntimeTraceBridge.Events;
            int start = Math.Max(0, events.Count - 80);
            for (int eventIndex = start; eventIndex < events.Count; eventIndex++)
                AddPlaybackLogRow(events[eventIndex], showTechnicalDetails);

            if (_traceList.childCount == 0)
                _traceList.Add(ScenarioEditorElements.CreateHintLabel("Press Test From Selected Step to see what happens here."));

            _overrideList.Clear();
            _previewRandomSeedField?.SetValueWithoutNotify(
                (int)Math.Min(int.MaxValue, ScenarioPreviewSettings.GetRandomSeed(_owner.SelectedEntry?.ScenarioId)));
            RebuildPreviewDecisions();
            RefreshOverrideVariableChoices();
            List<ScenarioPreviewSettings.VariableOverride> overrides = ScenarioPreviewSettings.GetOverrides(_owner.SelectedEntry?.ScenarioId);
            for (int overrideIndex = 0; overrideIndex < overrides.Count; overrideIndex++)
                _overrideList.Add(BuildTestVariableRow(overrides[overrideIndex], overrideIndex));
        }

        private void AddPlaybackLogRow(ScenarioTraceEvent traceEvent, bool showTechnicalDetails)
        {
            string text = showTechnicalDetails ? FormatRawTraceEvent(traceEvent) : DescribeTraceEvent(traceEvent);
            if (text == null) return;
            ScenarioTraceEvent captured = traceEvent;
            Button traceButton = ScenarioEditorElements.CreateListRowButton(text, () =>
            {
                if (string.IsNullOrWhiteSpace(captured.ScenarioId)) return;
                _owner.GoToLocation(ScenarioNavigationLocation.ForCommand(captured.ScenarioId,
                    captured.CommandIndex >= 0 ? captured.CommandIndex : -1));
            });
            if (traceEvent.Kind == ScenarioTraceEventKind.CommandFailed) traceButton.style.color = ScenarioEditorElements.ErrorTextColor;
            else if (traceEvent.Kind == ScenarioTraceEventKind.PreviewSetupBlocked) traceButton.style.color = ScenarioEditorElements.WarningTextColor;
            _traceList.Add(traceButton);
            if (!showTechnicalDetails) return;
            AddPlaybackConditionDetails(traceEvent.ConditionEvaluation);
            if (traceEvent.Decision != null)
            {
                _traceList.Add(new Label($"  Decision {traceEvent.Decision.ChoiceId} -> {traceEvent.Decision.TargetScenarioId} (visit {traceEvent.Decision.VisitOrdinal})"));
            }
        }

        private void AddPlaybackConditionDetails(ScenarioConditionGroupEvaluation evaluation)
        {
            if (evaluation == null) return;
            if (evaluation.Expression != null)
            {
                _traceList.Add(new Label($"  if: {evaluation.Expression}"));
                foreach (ScenarioVariableRead read in evaluation.Reads)
                    _traceList.Add(new Label($"    {read.Key} = {read.Value}{(read.IsMissing ? " (not set)" : string.Empty)}"));
                return;
            }

            for (int conditionIndex = 0; conditionIndex < evaluation.Conditions.Count; conditionIndex++)
            {
                ScenarioConditionEvaluation condition = evaluation.Conditions[conditionIndex];
                string state = condition.IsMissing ? "missing" : $"actual={condition.ActualValue}";
                string invalid = condition.HasInvalidComparisonValue ? ", invalid comparison" : string.Empty;
                _traceList.Add(new Label($"  {condition.VariableKey} {condition.Operator} {condition.CompareValue}: {condition.Result} ({state}{invalid})"));
            }
        }

        private VisualElement BuildTestVariableRow(ScenarioPreviewSettings.VariableOverride value, int overrideIndex)
        {
            int capturedIndex = overrideIndex;
            VisualElement row = new VisualElement();
            row.AddToClassList("scenario-editor__row");
            bool isCurrent = GetTestVariableType(value.Key) == value.Type;
            Label label = new Label($"{value.Key} = {value.Value}" + (isCurrent ? string.Empty : "  (no longer in the variable list)"));
            if (!isCurrent) label.style.color = ScenarioEditorElements.ErrorTextColor;
            label.AddToClassList("scenario-editor__grow");
            row.Add(label);
            row.Add(new Button(() => RemovePreviewOverride(capturedIndex)) { text = "Remove" });
            return row;
        }

        private void RefreshOverrideVariableChoices()
        {
            if (_overrideKeyField == null) return;
            List<string> keys = new List<string>();
            if (_owner.Index != null)
            {
                foreach (KeyValuePair<string, BlackboardPresetEntry> pair in _owner.Index.VariableSchema) keys.Add(pair.Key);
                foreach (string key in _owner.Index.ValidationInputs.InferredVariables.Keys)
                    if (!_owner.Index.VariableSchema.ContainsKey(key)) keys.Add(key);
            }
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            _overrideKeyField.choices = keys;
            if (!keys.Contains(_overrideKey)) _overrideKey = string.Empty;
            _overrideKeyField.SetValueWithoutNotify(string.IsNullOrEmpty(_overrideKey) ? null : _overrideKey);
            UpdateOverrideValueHint();
        }

        internal static string FormatRawTraceEvent(ScenarioTraceEvent traceEvent)
        {
            string location = string.IsNullOrWhiteSpace(traceEvent.ScenarioId)
                ? string.Empty
                : $"[{traceEvent.ScenarioId} #{traceEvent.CommandIndex}] ";
            string detail = traceEvent.ConditionEvaluation == null
                ? string.Empty
                : $" [condition: {traceEvent.ConditionEvaluation.Result}, short-circuit: {traceEvent.ConditionEvaluation.ShortCircuitIndex}]";
            return $"{location}{traceEvent.Kind}: {traceEvent.Message}{detail}";
        }

        internal static string DescribeTraceEvent(ScenarioTraceEvent traceEvent)
        {
            string step = traceEvent.CommandIndex >= 0
                ? $"{traceEvent.ScenarioId}, step {traceEvent.CommandIndex + 1}: "
                : string.Empty;
            switch (traceEvent.Kind)
            {
                case ScenarioTraceEventKind.ScenarioStarted:
                    return $"Started {traceEvent.ScenarioId}";
                case ScenarioTraceEventKind.ScenarioCompleted:
                    return $"Finished {traceEvent.ScenarioId}";
                case ScenarioTraceEventKind.CommandStarted:
                    return step + traceEvent.Message;
                case ScenarioTraceEventKind.CommandFailed:
                    return $"{step}failed. {traceEvent.Message}";
                case ScenarioTraceEventKind.ConditionEvaluated:
                    if (traceEvent.ConditionEvaluation?.Error != null)
                        return $"{step}condition could not be worked out. {traceEvent.ConditionEvaluation.Error}";
                    bool passed = traceEvent.ConditionEvaluation?.Result ?? false;
                    return step + (passed ? "condition was true" : "condition was false");
                case ScenarioTraceEventKind.BranchSelected:
                case ScenarioTraceEventKind.ChoiceSelected:
                    string target = traceEvent.Decision?.TargetScenarioId ?? ReadQuotedTarget(traceEvent.Message);
                    return string.IsNullOrEmpty(target) ? step + traceEvent.Message : $"{step}going to {target}";
                case ScenarioTraceEventKind.VariableChanged:
                    return step + traceEvent.Message;
                case ScenarioTraceEventKind.PreviewSetupBlocked:
                    return $"{step}waiting for you to pick an option under Choices for Test Runs, then test again.";
                case ScenarioTraceEventKind.PreviewSetupCompleted:
                    return $"Reached the selected step ({traceEvent.ScenarioId}, step {traceEvent.CommandIndex + 1})";
                default:
                    return null;
            }
        }

        private static string ReadQuotedTarget(string message)
        {
            if (string.IsNullOrEmpty(message)) return null;
            int arrow = message.LastIndexOf("-> '", StringComparison.Ordinal);
            if (arrow < 0) return null;
            int start = arrow + 4;
            int end = message.IndexOf('\'', start);
            return end > start ? message.Substring(start, end - start) : null;
        }

        private void RebuildPreviewDecisions()
        {
            if (_previewDecisionList == null) return;
            _previewDecisionList.Clear();
            bool showTechnicalDetails = ScenarioEditorWindow.ShowTechnicalDetails;
            string rootId = _owner.SelectedEntry?.ScenarioId;
            ScenarioTextEditBuffer buffer = _owner.TextBuffer;
            bool working = buffer != null && buffer.IsDirty;
            List<ScenarioPreviewDecision> decisions = ScenarioPreviewSettings.GetDecisions(rootId, working);

            ScenarioPreviewChoice question = ScenarioRuntimeTraceBridge.PendingChoice;
            if (question != null && question.Location.RootScenarioId == rootId)
                AddPendingChoiceQuestion(question, decisions, rootId, working, showTechnicalDetails);

            foreach (ScenarioPreviewDecision decision in decisions)
                _previewDecisionList.Add(BuildSavedChoiceRow(decision, decisions, rootId, working, showTechnicalDetails));

            if (_previewDecisionList.childCount == 0)
                _previewDecisionList.Add(ScenarioEditorElements.CreateHintLabel(
                    "None yet. When Play from the beginning reaches a choice, you pick the option here."));
        }

        private void AddPendingChoiceQuestion(ScenarioPreviewChoice question, List<ScenarioPreviewDecision> decisions,
            string rootId, bool working, bool showTechnicalDetails)
        {
            string prompt = $"The test run needs to know which option to take at {question.Location.ScenarioId}, " +
                            $"step {question.Location.CommandIndex + 1}" +
                            (question.Location.InvocationOrdinal > 0 ? $" (visit {question.Location.InvocationOrdinal + 1})" : string.Empty) +
                            ". Pick one, stop Play Mode, then test again.";
            if (showTechnicalDetails) prompt += $"\n{question.Message}";
            _previewDecisionList.Add(new HelpBox(prompt, HelpBoxMessageType.Warning));
            foreach (ScenarioPreviewChoiceOption option in question.Options)
            {
                ScenarioPreviewChoiceOption captured = option;
                string optionText = string.IsNullOrWhiteSpace(option.Label) ? option.TargetScenarioId : option.Label;
                if (showTechnicalDetails)
                {
                    string optionName = string.IsNullOrEmpty(option.ChoiceId) ? $"option {option.OptionIndex + 1}" : option.ChoiceId;
                    optionText += $" [{optionName}] -> {option.TargetScenarioId}";
                }
                Button select = new Button(() =>
                {
                    decisions.RemoveAll(value => value.ScenarioId == question.Location.ScenarioId &&
                        value.CommandIndex == question.Location.CommandIndex && value.InvocationOrdinal == question.Location.InvocationOrdinal);
                    ScenarioPreviewDecision answer = question.Location.Clone();
                    answer.ChoiceId = captured.ChoiceId;
                    answer.OptionIndex = captured.OptionIndex;
                    answer.TargetScenarioId = captured.TargetScenarioId;
                    answer.TargetType = captured.TargetType;
                    decisions.Add(answer);
                    ScenarioPreviewSettings.SetDecisions(rootId, working, decisions);
                    _owner.ShowNotification(new GUIContent("Choice saved. Stop Play Mode, then test again to use it."));
                    Rebuild();
                }) { text = optionText };
                select.SetEnabled(option.IsEnabled);
                _previewDecisionList.Add(select);
                if (!option.IsEnabled)
                    _previewDecisionList.Add(ScenarioEditorElements.CreateHintLabel(option.UnavailableReason ?? "Not available at this point in the test run."));
            }
        }

        private VisualElement BuildSavedChoiceRow(ScenarioPreviewDecision decision, List<ScenarioPreviewDecision> decisions,
            string rootId, bool working, bool showTechnicalDetails)
        {
            ScenarioPreviewDecision captured = decision;
            VisualElement row = new VisualElement();
            row.AddToClassList("scenario-editor__row");
            string text = $"{decision.ScenarioId}, step {decision.CommandIndex + 1}: go to {decision.TargetScenarioId}" +
                          (decision.InvocationOrdinal > 0 ? $" (visit {decision.InvocationOrdinal + 1})" : string.Empty);
            if (showTechnicalDetails)
                text += $" [{(string.IsNullOrEmpty(decision.ChoiceId) ? $"option {decision.OptionIndex + 1}" : decision.ChoiceId)}]";
            Label label = new Label(text);
            label.AddToClassList("scenario-editor__grow");
            row.Add(label);
            row.Add(new Button(() =>
            {
                decisions.Remove(captured);
                ScenarioPreviewSettings.SetDecisions(rootId, working, decisions);
                Rebuild();
            }) { text = "Remove" });
            return row;
        }

        internal void AddPreviewOverride()
        {
            if (string.IsNullOrWhiteSpace(_overrideKey)) return;
            VariableType? type = GetTestVariableType(_overrideKey.Trim());
            if (type == null)
            {
                _owner.ShowNotification(new GUIContent("Pick a variable from the list first."));
                return;
            }

            ScenarioVariableOverride candidate = new ScenarioVariableOverride
            {
                Key = _overrideKey.Trim(),
                Value = _overrideValue,
                Type = type.Value,
            };
            ScenarioBlackboardPreset preset = AssetDatabase.LoadAssetAtPath<ScenarioBlackboardPreset>(
                ScenarioEngineSettings.instance.BlackboardPresetPath);
            string error = "The configured blackboard preset is unavailable.";
            if (preset == null || !preset.TryValidateOverride(candidate, out error, _owner.Index.ValidationInputs.GetVariableType))
            {
                _owner.ShowNotification(new GUIContent(error));
                return;
            }

            List<ScenarioPreviewSettings.VariableOverride> overrides = ScenarioPreviewSettings.GetOverrides(_owner.SelectedEntry?.ScenarioId);
            for (int overrideIndex = overrides.Count - 1; overrideIndex >= 0; overrideIndex--)
            {
                if (string.Equals(overrides[overrideIndex].Key, candidate.Key, StringComparison.Ordinal))
                    overrides.RemoveAt(overrideIndex);
            }

            overrides.Add(new ScenarioPreviewSettings.VariableOverride
            {
                Key = candidate.Key,
                Value = _overrideValue,
                Type = candidate.Type,
            });
            ScenarioPreviewSettings.SetOverrides(_owner.SelectedEntry?.ScenarioId, overrides);
            _overrideValue = string.Empty;
            _overrideValueField?.SetValueWithoutNotify(string.Empty);
            Rebuild();
        }

        internal void RemovePreviewOverride(int index)
        {
            List<ScenarioPreviewSettings.VariableOverride> overrides = ScenarioPreviewSettings.GetOverrides(_owner.SelectedEntry?.ScenarioId);
            if (index < 0 || index >= overrides.Count) return;
            overrides.RemoveAt(index);
            ScenarioPreviewSettings.SetOverrides(_owner.SelectedEntry?.ScenarioId, overrides);
            Rebuild();
        }

        internal void ClearPreviewOverrides()
        {
            ScenarioPreviewSettings.SetOverrides(_owner.SelectedEntry?.ScenarioId, new List<ScenarioPreviewSettings.VariableOverride>());
            Rebuild();
        }

        internal void PlayFromSelectedCommand()
        {
            if (_owner.SelectedEntry == null) return;
            _owner.ParsePendingText();
            if (_owner.TextBuffer != null && _owner.TextBuffer.IsDirty && _owner.TextBuffer.HasErrors)
            {
                _owner.ShowNotification(new GUIContent("Fix the errors in this scenario (see Problems) before testing."));
                return;
            }
            IScenario workingScenario = null;
            if (_owner.TextBuffer != null && _owner.TextBuffer.IsDirty)
            {
                ScenarioTextDocument previewDocument = ScenarioTextParser.ParseDocument(_owner.TextBuffer.Text, _owner.TextBuffer.ScenarioId);
                workingScenario = new TextScenario(_owner.TextBuffer.ScenarioId, new List<CommandBase>(previewDocument.Commands));
            }
            string revisionHash = workingScenario == null ? null : ScenarioContentHash.Calculate(_owner.TextBuffer.Text);
            ScenarioPreviewRequest request = new ScenarioPreviewRequest
            {
                ScenarioId = _owner.SelectedEntry.ScenarioId,
                StartCommandIndex = Math.Max(0, _owner.SelectedCommandIndex),
                VariableOverrides = ScenarioPreviewSettings.GetOverrides(_owner.SelectedEntry.ScenarioId),
                WorkingScenario = workingScenario,
                WorkingRevisionHash = revisionHash,
                StartMode = _owner.PreviewStartMode,
                Decisions = ScenarioPreviewSettings.GetDecisions(_owner.SelectedEntry.ScenarioId, workingScenario != null),
                RandomSeed = ScenarioPreviewSettings.GetRandomSeed(_owner.SelectedEntry.ScenarioId),
            };
            if (!ScenarioPreviewSceneGenerator.TryStartPreview(request, out string error))
            {
                _owner.ShowNotification(new GUIContent(error));
            }
        }
    }
}