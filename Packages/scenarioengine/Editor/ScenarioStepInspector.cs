using System.Collections.Generic;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    internal sealed class ScenarioStepInspector
    {
        internal const string FieldsClass = "scenario-editor__step-fields";

        private readonly ScenarioEditorWindow _owner;
        private SerializedObject _serializedScenario;
        private int _rejectedStepEditIndex = -1;
        private string _rejectedStepEditMessage;
        private bool _fieldEditWriteQueued;
        private bool _isWritingFieldEdits;

        internal SerializedObject SerializedScenario => _serializedScenario;
        internal int RejectedEditIndex => _rejectedStepEditIndex;
        internal string RejectedEditMessage => _rejectedStepEditMessage;

        private sealed class ShownStep
        {
            public SerializedObject SerializedScenario;
            public CommandBase Command;
            public string HandledContent;
            public VisualElement Warnings;
            public bool ShowsCommandFields;
        }

        internal ScenarioStepInspector(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        internal void Attach(Foldout card, int commandIndex)
        {
            _owner.ParsePendingText();
            if (FindFields(card) != null) return;
            VisualElement fields = new VisualElement();
            fields.AddToClassList(FieldsClass);
            card.Add(fields);
            Rebuild(fields, commandIndex);
        }

        internal void Refresh(Foldout card, int commandIndex)
        {
            VisualElement fields = FindFields(card);
            if (fields == null) return;
            CommandBase command = _owner.GetStepCommand(commandIndex);
            if (fields.userData is ShownStep shown && command != null && shown.SerializedScenario == _serializedScenario &&
                ReferenceEquals(shown.Command, command) && shown.ShowsCommandFields == HasScriptForm(command))
            {
                ShowWarnings(shown.Warnings, commandIndex, command);
                return;
            }

            Rebuild(fields, commandIndex);
        }

        internal void OpenSerializedScenario()
        {
            Object target = _owner.SelectedEntry?.SourceKind == ScenarioSourceKind.SoScenario
                ? _owner.SelectedEntry.Asset
                : _owner.TextBuffer;
            if (target == null) return;
            if (_serializedScenario != null && _serializedScenario.targetObject == target) return;
            CloseSerializedScenario();
            _serializedScenario = new SerializedObject(target);
        }

        internal void CloseSerializedScenario()
        {
            if (_serializedScenario == null) return;
            List<Foldout> cards = _owner.CommandCards;
            for (int cardIndex = 0; cardIndex < cards.Count; cardIndex++)
            {
                VisualElement fields = FindFields(cards[cardIndex]);
                if (fields == null) continue;
                fields.Unbind();
                fields.Clear();
                fields.userData = null;
            }

            _serializedScenario.Dispose();
            _serializedScenario = null;
        }

        internal void RememberHandledContent(int commandIndex)
        {
            if (FindShownStep(commandIndex) is { Command: { } command } shown)
                shown.HandledContent = JsonUtility.ToJson(command);
        }

        internal void WriteFieldEdits()
        {
            if (_isWritingFieldEdits || _serializedScenario == null) return;
            _isWritingFieldEdits = true;
            try
            {
                List<Foldout> cards = _owner.CommandCards;
                for (int commandIndex = 0; commandIndex < cards.Count; commandIndex++)
                {
                    if (FindShownStep(commandIndex) is not { Command: { } command, HandledContent: { } handledContent }) continue;
                    if (JsonUtility.ToJson(command) != handledContent) _owner.HandleInlineCommandChanged(commandIndex);
                }
            }
            finally
            {
                _isWritingFieldEdits = false;
            }
        }

        internal void ForgetRejectedEdit()
        {
            int previousIndex = _rejectedStepEditIndex;
            _rejectedStepEditIndex = -1;
            RefreshCard(previousIndex);
        }

        internal void ShowRejectedEdit(int commandIndex, string message)
        {
            _rejectedStepEditIndex = commandIndex;
            _rejectedStepEditMessage = message;
            RefreshCard(commandIndex);
        }

        private void RefreshCard(int commandIndex)
        {
            List<Foldout> cards = _owner.CommandCards;
            if (commandIndex >= 0 && commandIndex < cards.Count) Refresh(cards[commandIndex], commandIndex);
        }

        private ShownStep FindShownStep(int commandIndex)
        {
            List<Foldout> cards = _owner.CommandCards;
            if (commandIndex < 0 || commandIndex >= cards.Count) return null;
            return FindFields(cards[commandIndex])?.userData as ShownStep;
        }

        private static VisualElement FindFields(Foldout card)
        {
            VisualElement content = card.contentContainer;
            for (int childIndex = 0; childIndex < content.childCount; childIndex++)
            {
                if (content[childIndex].ClassListContains(FieldsClass)) return content[childIndex];
            }

            return null;
        }

        private void Rebuild(VisualElement fields, int commandIndex)
        {
            fields.Unbind();
            fields.Clear();
            CommandBase command = _owner.GetStepCommand(commandIndex);
            ShownStep shown = new ShownStep
            {
                SerializedScenario = _serializedScenario, Command = command, Warnings = new VisualElement(),
            };
            fields.userData = shown;
            if (_serializedScenario == null || command == null) return;

            fields.Add(shown.Warnings);
            shown.ShowsCommandFields = HasScriptForm(command);
            ShowWarnings(shown.Warnings, commandIndex, command);
            if (!shown.ShowsCommandFields) return;

            _serializedScenario.UpdateIfRequiredOrScript();
            SerializedProperty commandProperty = _serializedScenario.FindProperty($"Commands.Array.data[{commandIndex}]");
            if (commandProperty == null) return;

            VisualElement commandFields = new VisualElement();
            FieldLayout.AddFields(commandFields, commandProperty, command.GetType());
            fields.Add(commandFields);
            commandFields.Bind(_serializedScenario);
            commandFields.TrackSerializedObjectValue(_serializedScenario, _ => WriteFieldEditsAfterBindingUpdate());
            shown.HandledContent = JsonUtility.ToJson(command);
        }

        private bool IsTextScenario => _owner.SelectedEntry.SourceKind == ScenarioSourceKind.TextScenario;

        private bool HasScriptForm(CommandBase command)
        {
            return !IsTextScenario || ScenarioCommandTextFormatter.CanFormat(command);
        }

        private void ShowWarnings(VisualElement warnings, int commandIndex, CommandBase command)
        {
            warnings.Clear();
            if (!HasScriptForm(command))
            {
                warnings.Add(new HelpBox(DescribeEditAsTextOnly(command), HelpBoxMessageType.Warning));
                return;
            }

            if (IsTextScenario && !ScenarioCommandTextFormatter.CanRoundTrip(command))
                warnings.Add(new HelpBox(
                    "Some settings in this step have no script form and would be lost if changed here. " +
                    "Use Edit as Text to keep them.", HelpBoxMessageType.Warning));

            if (commandIndex == _rejectedStepEditIndex)
                warnings.Add(new HelpBox(_rejectedStepEditMessage, HelpBoxMessageType.Warning));
        }

        private static string DescribeEditAsTextOnly(CommandBase command)
        {
            if (ScenarioCommandCatalog.TryGetDescriptor(command.GetType(), out ScenarioCommandDescriptor descriptor) &&
                descriptor.UnsupportedTextFields.Count > 0)
                return "This step can only be edited with Edit as Text, because these settings have no script form: " +
                       $"{string.Join(", ", descriptor.UnsupportedTextFields)}.";
            return "This step can only be edited with Edit as Text.";
        }

        private void WriteFieldEditsAfterBindingUpdate()
        {
            if (_fieldEditWriteQueued) return;
            _fieldEditWriteQueued = true;
            EditorApplication.delayCall += WriteQueuedFieldEdits;
        }

        private void WriteQueuedFieldEdits()
        {
            _fieldEditWriteQueued = false;
            if (_owner != null) WriteFieldEdits();
        }
    }
}