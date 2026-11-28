using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomEditor(typeof(SoScenario))]
    internal sealed class SoScenarioEditor : UnityEditor.Editor
    {
        private const long ExternalChangePollMilliseconds = 250;

        private readonly List<long> _shownCommandIds = new List<long>();
        private SerializedProperty _commands;
        private VisualElement _commandList;
        private HelpBox _scenarioIdProblem;
        private string _handledScenarioId;

        public override VisualElement CreateInspectorGUI()
        {
            VisualElement root = new VisualElement();
            _commands = serializedObject.FindProperty(nameof(SoScenario.Commands));
            _handledScenarioId = ((SoScenario)target).ScenarioId;

            PropertyField scenarioId = new PropertyField(serializedObject.FindProperty(nameof(SoScenario.ScenarioId)));
            scenarioId.RegisterValueChangeCallback(evt => HandleScenarioIdChanged(evt.changedProperty.stringValue));
            root.Add(scenarioId);
            _scenarioIdProblem = new HelpBox(string.Empty, HelpBoxMessageType.Error);
            root.Add(_scenarioIdProblem);
            ShowScenarioIdProblem(_handledScenarioId);

            root.Add(CreateCommandsHeader());
            _commandList = new VisualElement();
            root.Add(_commandList);
            RebuildCommandList();
            root.schedule.Execute(RebuildCommandListIfCommandsChanged).Every(ExternalChangePollMilliseconds);
            return root;
        }

        private void HandleScenarioIdChanged(string scenarioId)
        {
            if (string.Equals(scenarioId, _handledScenarioId, StringComparison.Ordinal)) return;
            _handledScenarioId = scenarioId;
            ShowScenarioIdProblem(scenarioId);
            ScenarioDatabaseUpdater.OnScenarioIdChanged((SoScenario)target);
        }

        private void ShowScenarioIdProblem(string scenarioId)
        {
            string problem = FindScenarioIdProblem(scenarioId);
            _scenarioIdProblem.text = problem;
            _scenarioIdProblem.style.display = problem == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private string FindScenarioIdProblem(string scenarioId)
        {
            if (string.IsNullOrWhiteSpace(scenarioId)) return "Scenario ID must not be empty.";
            foreach (string guid in AssetDatabase.FindAssets("t:SoScenario"))
            {
                SoScenario other = AssetDatabase.LoadAssetAtPath<SoScenario>(AssetDatabase.GUIDToAssetPath(guid));
                if (other != null && other != target && other.ScenarioId == scenarioId)
                    return $"Duplicate ID '{scenarioId}' already used by '{other.name}'.";
            }

            return null;
        }

        private VisualElement CreateCommandsHeader()
        {
            VisualElement header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.marginTop = 10f;

            Label title = new Label("Scenario Commands");
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.flexGrow = 1f;
            header.Add(title);

            Button addCommand = new Button { text = "Add Command" };
            addCommand.clicked += () => ShowAddCommandMenu(addCommand.worldBound);
            header.Add(addCommand);
            return header;
        }

        private void ShowAddCommandMenu(Rect anchor)
        {
            GenericMenu menu = new GenericMenu();
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                Type commandType = descriptors[descriptorIndex].Type;
                menu.AddItem(new GUIContent(descriptors[descriptorIndex].MenuPath), false, () => AddCommand(commandType));
            }

            menu.DropDown(anchor);
        }

        internal void AddCommand(Type commandType)
        {
            if (!TryCreateCommand(commandType, out CommandBase command)) return;

            serializedObject.Update();
            int newIndex = _commands.arraySize;
            _commands.arraySize = newIndex + 1;
            _commands.GetArrayElementAtIndex(newIndex).managedReferenceValue = command;
            serializedObject.ApplyModifiedProperties();
            RebuildCommandList();
        }

        internal void MoveCommand(int commandIndex, int destinationIndex)
        {
            serializedObject.Update();
            if (destinationIndex < 0 || destinationIndex >= _commands.arraySize) return;
            _commands.MoveArrayElement(commandIndex, destinationIndex);
            serializedObject.ApplyModifiedProperties();
            RebuildCommandList();
        }

        internal void DeleteCommand(int commandIndex)
        {
            serializedObject.Update();
            if (commandIndex >= _commands.arraySize) return;
            _commands.DeleteArrayElementAtIndex(commandIndex);
            serializedObject.ApplyModifiedProperties();
            RebuildCommandList();
        }

        private static bool TryCreateCommand(Type commandType, out CommandBase command)
        {
            try
            {
                command = Activator.CreateInstance(commandType) as CommandBase;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                command = null;
                Debug.LogError($"[SoScenarioEditor] Could not create command '{commandType.Name}': {exception.Message}");
                return false;
            }

            if (command != null) return true;
            Debug.LogError($"[SoScenarioEditor] '{commandType.Name}' is not a scenario command.");
            return false;
        }

        internal void MoveShownCommand(long commandId, int offset)
        {
            if (!TryFindCommandIndex(commandId, out int commandIndex)) return;
            MoveCommand(commandIndex, commandIndex + offset);
        }

        internal void DeleteShownCommand(long commandId)
        {
            if (!TryFindCommandIndex(commandId, out int commandIndex)) return;
            DeleteCommand(commandIndex);
        }

        private bool TryFindCommandIndex(long commandId, out int commandIndex)
        {
            serializedObject.Update();
            for (commandIndex = 0; commandIndex < _commands.arraySize; commandIndex++)
            {
                if (_commands.GetArrayElementAtIndex(commandIndex).managedReferenceId == commandId) return true;
            }

            RebuildCommandList();
            return false;
        }

        private void RebuildCommandListIfCommandsChanged()
        {
            serializedObject.UpdateIfRequiredOrScript();
            if (_commands.arraySize != _shownCommandIds.Count)
            {
                RebuildCommandList();
                return;
            }

            for (int commandIndex = 0; commandIndex < _shownCommandIds.Count; commandIndex++)
            {
                if (_commands.GetArrayElementAtIndex(commandIndex).managedReferenceId == _shownCommandIds[commandIndex]) continue;
                RebuildCommandList();
                return;
            }
        }

        private void RebuildCommandList()
        {
            _commandList.Unbind();
            _commandList.Clear();
            _shownCommandIds.Clear();
            serializedObject.UpdateIfRequiredOrScript();
            SoScenario scenario = (SoScenario)target;
            for (int commandIndex = 0; commandIndex < _commands.arraySize; commandIndex++)
            {
                SerializedProperty commandProperty = _commands.GetArrayElementAtIndex(commandIndex);
                _shownCommandIds.Add(commandProperty.managedReferenceId);
                CommandBase command = commandIndex < scenario.Commands.Count ? scenario.Commands[commandIndex] : null;
                _commandList.Add(CreateCommandFoldout(commandIndex, commandProperty, command));
            }

            _commandList.Bind(serializedObject);
        }

        private VisualElement CreateCommandFoldout(int commandIndex, SerializedProperty commandProperty, CommandBase command)
        {
            long commandId = commandProperty.managedReferenceId;
            Foldout foldout = new Foldout
            {
                text = ScenarioEditorWindow.BuildCommandSummary(commandIndex, command),
                value = false,
                viewDataKey = $"SoScenarioCommand{commandId}",
            };
            Toggle titleToggle = foldout.Q<Toggle>(className: Foldout.toggleUssClassName);
            titleToggle.tooltip = "Right-click to move or delete this command.";
            titleToggle.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("Move Up", _ => MoveShownCommand(commandId, -1));
                evt.menu.AppendAction("Move Down", _ => MoveShownCommand(commandId, 1));
                evt.menu.AppendSeparator();
                evt.menu.AppendAction("Delete Command", _ => DeleteShownCommand(commandId));
            }));
            if (command == null) return foldout;

            HelpBox runError = new HelpBox(string.Empty, HelpBoxMessageType.Error);
            foldout.Add(runError);
            ShowRunError(runError, command);
            foldout.schedule.Execute(() => ShowRunError(runError, command)).Every(ExternalChangePollMilliseconds);

            FieldLayout.AddFields(foldout, commandProperty, command.GetType());
            foldout.TrackSerializedObjectValue(serializedObject,
                _ => foldout.text = ScenarioEditorWindow.BuildCommandSummary(commandIndex, command));
            return foldout;
        }

        private static void ShowRunError(HelpBox runError, CommandBase command)
        {
            bool failedIdWasEditedAway = command.HasError && !string.IsNullOrEmpty(command.ErrorFailedId) &&
                                         !JsonUtility.ToJson(command).Contains(command.ErrorFailedId);
            if (failedIdWasEditedAway)
            {
                command.HasError = false;
                command.ErrorMessage = null;
                command.ErrorFailedId = null;
            }

            bool hasError = command.HasError && !string.IsNullOrEmpty(command.ErrorMessage);
            runError.text = hasError ? command.ErrorMessage : string.Empty;
            runError.style.display = hasError ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}