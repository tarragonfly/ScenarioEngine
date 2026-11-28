using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>Builds and refreshes the speaker, line and choice-option fields shown on step cards, and turns edits in them into step edits.</summary>
    internal sealed class ScenarioStepCardFields
    {
        private readonly ScenarioEditorWindow _owner;
        private Dictionary<string, string> _characterNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private List<CharacterProfile> _characters = new List<CharacterProfile>();

        internal Dictionary<string, string> CharacterNames => _characterNames;

        internal ScenarioStepCardFields(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        /// <summary>Loads the characters for the speaker picker, plus ID to display name so step titles read "Narrator" instead of "NAR".</summary>
        internal void LoadCharacters()
        {
            _characters = ScenarioCharacterCatalog.LoadProfiles();
            _characterNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int characterIndex = 0; characterIndex < _characters.Count; characterIndex++)
            {
                CharacterProfile character = _characters[characterIndex];
                _characterNames[character.Id] = ScenarioCharacterCatalog.EditorName(character);
            }
        }

        /// <summary>The controls that show and edit a step's content right on its card, without opening it.</summary>
        internal sealed class StepCardControls
        {
            public string KindClass;
            public VisualElement InlineEditor;
            public VisualElement ChoiceOptions;
            public Button SpeakerChip;
            public TextField LineField;
            public Button AddOptionButton;
            public Toggle NestsTargetToggle;
            public readonly List<ChoiceOptionRow> OptionRows = new List<ChoiceOptionRow>();
        }

        internal sealed class ChoiceOptionRow
        {
            public TextField LabelField;
            public TextField ChoiceIdField;
            public TextField SetsField;
            public Label ConditionLabel;
            public Button TargetButton;
            public Button RemoveButton;
        }

        /// <summary>Updates a card's title and in-card editors in place, so typing elsewhere keeps its focus.</summary>
        internal void Refresh(Foldout card, int commandIndex, CommandBase command)
        {
            if (card.userData is not StepCardControls controls) return;
            string kindClass = ScenarioEditorWindow.GetStepKindClass(command);
            if (controls.KindClass != kindClass)
            {
                if (controls.KindClass != null) card.RemoveFromClassList(controls.KindClass);
                card.AddToClassList(kindClass);
                controls.KindClass = kindClass;
            }

            bool editable = CanEditOnCard(command);
            if (command is CommandTextDialogue dialogue)
            {
                card.text = $"{commandIndex + 1}.";
                RefreshDialogueEditor(controls, commandIndex, dialogue, editable);
            }
            else
            {
                card.text = command is CommandChoice ? $"{commandIndex + 1}. Choice" : ScenarioEditorWindow.BuildCommandSummary(commandIndex, command, _characterNames);
                controls.InlineEditor.Clear();
                controls.SpeakerChip = null;
                controls.LineField = null;
            }

            if (command is CommandChoice choice) RefreshChoiceEditor(card, controls, commandIndex, choice, editable);
            else
            {
                controls.ChoiceOptions.Clear();
                controls.OptionRows.Clear();
            }

            card.EnableInClassList("scenario-editor__step--inline", controls.LineField != null);
        }

        /// <summary>
        /// Text scenario steps are edited on the card only when their script form keeps every setting;
        /// otherwise the card shows them read-only and the details point to Edit as Text.
        /// </summary>
        internal bool CanEditOnCard(CommandBase command)
        {
            if (command == null || _owner.SelectedEntry == null) return false;
            if (_owner.SelectedEntry.SourceKind == ScenarioSourceKind.SoScenario) return true;
            return ScenarioCommandTextFormatter.CanFormat(command) && ScenarioCommandTextFormatter.CanRoundTrip(command);
        }

        private void RefreshDialogueEditor(StepCardControls controls, int commandIndex, CommandTextDialogue dialogue, bool editable)
        {
            if (controls.LineField == null)
            {
                controls.InlineEditor.Clear();
                controls.SpeakerChip = new Button();
                controls.SpeakerChip.AddToClassList("scenario-editor__speaker-chip");
                Button chip = controls.SpeakerChip;
                chip.clicked += () => ShowSpeakerMenu(commandIndex, chip.worldBound);
                controls.InlineEditor.Add(chip);

                TextField lineField = new TextField { multiline = true, isDelayed = true };
                lineField.AddToClassList("scenario-editor__line-field");
                lineField.tooltip = "The line as the player reads it. Enter keeps the change, Shift+Enter starts a new line, Esc cancels.";
                RegisterInlineTextKeys(lineField, () => (_owner.GetStepCommand(commandIndex) as CommandTextDialogue)?.DialogueLine);
                lineField.RegisterValueChangedCallback(evt => _owner.EditStep(commandIndex, "Edit Dialogue Line", command =>
                {
                    if (command is not CommandTextDialogue edited || edited.DialogueLine == evt.newValue) return false;
                    edited.DialogueLine = evt.newValue;
                    return true;
                }));
                controls.InlineEditor.Add(lineField);
                controls.LineField = lineField;
            }

            string speakerId = dialogue.SpeakerId ?? string.Empty;
            bool knownSpeaker = TryGetCharacter(speakerId, out CharacterProfile character);
            string speakerName = knownSpeaker ? ScenarioCharacterCatalog.EditorName(character) : speakerId;
            controls.SpeakerChip.text = string.IsNullOrEmpty(speakerName) ? "Pick speaker" : speakerName;
            controls.SpeakerChip.style.backgroundColor = GetSpeakerColor(speakerId);
            controls.SpeakerChip.EnableInClassList("scenario-editor__speaker-chip--unknown", !knownSpeaker);
            controls.SpeakerChip.tooltip = knownSpeaker
                ? $"Speaker: {speakerName}. Click to change who says this line."
                : $"'{speakerId}' is not a known character. Click to pick one.";
            controls.SpeakerChip.SetEnabled(editable);
            if (!IsBeingEdited(controls.LineField)) controls.LineField.SetValueWithoutNotify(dialogue.DialogueLine ?? string.Empty);
            controls.LineField.SetEnabled(editable);
        }

        private void RefreshChoiceEditor(Foldout card, StepCardControls controls, int commandIndex, CommandChoice choice, bool editable)
        {
            List<ChoiceEntry> options = choice.Choices ?? new List<ChoiceEntry>();
            if (controls.OptionRows.Count != options.Count)
                BuildChoiceOptionRows(card, controls, commandIndex, options.Count);

            for (int optionIndex = 0; optionIndex < options.Count; optionIndex++)
                RefreshChoiceOptionRow(controls.OptionRows[optionIndex], options[optionIndex], editable, options.Count, choice.NestsTarget);

            controls.AddOptionButton.SetEnabled(editable);
            controls.NestsTargetToggle.SetValueWithoutNotify(choice.NestsTarget);
            controls.NestsTargetToggle.SetEnabled(editable);
        }

        private void BuildChoiceOptionRows(Foldout card, StepCardControls controls, int commandIndex, int optionCount)
        {
            controls.ChoiceOptions.Clear();
            controls.OptionRows.Clear();
            for (int optionIndex = 0; optionIndex < optionCount; optionIndex++)
            {
                ChoiceOptionRow row = BuildChoiceOptionRow(card, commandIndex, optionIndex);
                controls.OptionRows.Add(row);
            }

            Button addOption = new Button(() => _owner.EditStep(commandIndex, "Add Choice Option", command => AddChoiceOption(command as CommandChoice)))
            {
                text = "+ Add Option",
                tooltip = "Add another option the player can pick. It starts with the same destination as the last option.",
            };
            addOption.AddToClassList("scenario-editor__choice-add");
            controls.ChoiceOptions.Add(addOption);
            controls.AddOptionButton = addOption;

            Toggle nestsTarget = new Toggle("Come back after the option")
            {
                tooltip = "On: the picked option's scenario plays, then this scenario continues after the choice, like @nest. Off: it jumps there, like @goto.",
            };
            nestsTarget.AddToClassList("scenario-editor__choice-nest");
            nestsTarget.RegisterValueChangedCallback(evt => _owner.EditStep(commandIndex, "Toggle Come Back After The Option", command =>
            {
                if (command is not CommandChoice edited || edited.NestsTarget == evt.newValue) return false;
                edited.NestsTarget = evt.newValue;
                return true;
            }));
            controls.ChoiceOptions.Add(nestsTarget);
            controls.NestsTargetToggle = nestsTarget;
        }

        private void RefreshChoiceOptionRow(ChoiceOptionRow row, ChoiceEntry option, bool editable, int optionCount, bool nestsTarget)
        {
            if (!IsBeingEdited(row.LabelField)) row.LabelField.SetValueWithoutNotify(option?.Label ?? string.Empty);
            if (!IsBeingEdited(row.ChoiceIdField)) row.ChoiceIdField.SetValueWithoutNotify(option?.ChoiceId ?? string.Empty);
            if (!IsBeingEdited(row.SetsField)) row.SetsField.SetValueWithoutNotify(VariableAssignment.Format(option?.Assignments));
            row.ConditionLabel.text = DescribeChoiceCondition(option);
            string targetId = option?.ResolvedTargetId;
            bool targetExists = !string.IsNullOrEmpty(targetId) && _owner.Index != null && _owner.Index.TryGetEntry(targetId, out _);
            if (string.IsNullOrEmpty(targetId)) row.TargetButton.text = "Pick where it leads";
            else if (targetExists) row.TargetButton.text = (nestsTarget ? "Plays " : "Goes to ") + targetId;
            else row.TargetButton.text = targetId + " (missing)";
            row.TargetButton.EnableInClassList("scenario-editor__choice-target--missing", !targetExists);
            row.LabelField.SetEnabled(editable);
            row.ChoiceIdField.SetEnabled(editable);
            row.SetsField.SetEnabled(editable);
            row.TargetButton.SetEnabled(editable);
            row.RemoveButton.SetEnabled(editable && optionCount > 1);
        }

        private ChoiceOptionRow BuildChoiceOptionRow(Foldout card, int commandIndex, int optionIndex)
        {
            VisualElement rowElement = new VisualElement();
            rowElement.AddToClassList("scenario-editor__choice-option");
            ChoiceOptionRow optionRow = new ChoiceOptionRow();

            optionRow.LabelField = BuildChoiceLabelField(commandIndex, optionIndex);
            rowElement.Add(optionRow.LabelField);

            optionRow.ChoiceIdField = BuildChoiceIdField(commandIndex, optionIndex);
            rowElement.Add(optionRow.ChoiceIdField);

            optionRow.SetsField = BuildChoiceSetsField(commandIndex, optionIndex);
            rowElement.Add(optionRow.SetsField);

            optionRow.ConditionLabel = new Label();
            optionRow.ConditionLabel.AddToClassList("scenario-editor__choice-condition");
            optionRow.ConditionLabel.tooltip = "When the player can pick this option. Open the step to change the condition.";
            optionRow.ConditionLabel.RegisterCallback<ClickEvent>(_ => card.value = true);
            rowElement.Add(optionRow.ConditionLabel);

            optionRow.TargetButton = new Button();
            optionRow.TargetButton.AddToClassList("scenario-editor__choice-target");
            optionRow.TargetButton.tooltip = "The scenario this option leads to.";
            Button targetButton = optionRow.TargetButton;
            targetButton.clicked += () => ShowChoiceTargetMenu(commandIndex, optionIndex, targetButton.worldBound);
            rowElement.Add(optionRow.TargetButton);

            optionRow.RemoveButton = BuildChoiceRemoveButton(commandIndex, optionIndex);
            rowElement.Add(optionRow.RemoveButton);

            VisualElement container = ((StepCardControls)card.userData).ChoiceOptions;
            container.Add(rowElement);
            return optionRow;
        }

        /// <summary>The in-card editor for what the player reads on a choice option.</summary>
        private TextField BuildChoiceLabelField(int commandIndex, int optionIndex)
        {
            TextField labelField = new TextField { isDelayed = true };
            labelField.AddToClassList("scenario-editor__choice-label");
            labelField.tooltip = "What the player sees for this option. Enter keeps the change, Esc cancels.";
            RegisterInlineTextKeys(labelField, () => GetChoiceOption(commandIndex, optionIndex)?.Label);
            labelField.RegisterValueChangedCallback(evt =>
            {
                if (string.IsNullOrWhiteSpace(evt.newValue))
                {
                    labelField.SetValueWithoutNotify(evt.previousValue);
                    _owner.ShowNotification(new GUIContent("An option needs some text for the player to read."));
                    return;
                }

                _owner.EditStep(commandIndex, "Edit Choice Option", command =>
                {
                    ChoiceEntry option = GetChoiceOption(command, optionIndex);
                    if (option == null || option.Label == evt.newValue) return false;
                    option.Label = evt.newValue;
                    return true;
                });
            });
            return labelField;
        }

        /// <summary>The in-card editor for a choice option's optional stable ID.</summary>
        private TextField BuildChoiceIdField(int commandIndex, int optionIndex)
        {
            TextField choiceIdField = new TextField { isDelayed = true };
            choiceIdField.AddToClassList("scenario-editor__choice-id");
            choiceIdField.textEdition.placeholder = "Choice ID";
            choiceIdField.tooltip = "Optional name for this option, such as BuyMap, when game code or saves need to know " +
                                    "it was picked. Changing the option text never changes it. Enter keeps the change, Esc cancels.";
            RegisterInlineTextKeys(choiceIdField, () => GetChoiceOption(commandIndex, optionIndex)?.ChoiceId);
            choiceIdField.RegisterValueChangedCallback(evt =>
            {
                string choiceId = evt.newValue?.Trim() ?? string.Empty;
                if (choiceId.Length > 0 && !ChoiceEntry.IsValidChoiceId(choiceId))
                {
                    choiceIdField.SetValueWithoutNotify(evt.previousValue);
                    _owner.ShowNotification(new GUIContent("A choice ID starts with a letter and uses only letters, digits or '_'."));
                    return;
                }

                _owner.EditStep(commandIndex, "Edit Choice ID", command =>
                {
                    ChoiceEntry option = GetChoiceOption(command, optionIndex);
                    if (option == null || (option.ChoiceId ?? string.Empty) == choiceId) return false;
                    option.ChoiceId = choiceId;
                    return true;
                });
            });
            return choiceIdField;
        }

        /// <summary>The in-card editor for the variables a choice option sets when picked.</summary>
        private TextField BuildChoiceSetsField(int commandIndex, int optionIndex)
        {
            TextField setsField = new TextField { isDelayed = true };
            setsField.AddToClassList("scenario-editor__choice-sets");
            setsField.textEdition.placeholder = "Sets";
            setsField.tooltip = "Variables to set when the player picks this option, for example HasMap=true; Gold-=10. " +
                                "Enter keeps the change, Esc cancels.";
            RegisterInlineTextKeys(setsField,
                () => VariableAssignment.Format(GetChoiceOption(commandIndex, optionIndex)?.Assignments));
            setsField.RegisterValueChangedCallback(evt =>
            {
                if (!ScenarioTextParser.TryParseAssignments(evt.newValue, out List<VariableAssignment> assignments, out string error))
                {
                    setsField.SetValueWithoutNotify(evt.previousValue);
                    _owner.ShowNotification(new GUIContent("Sets: " + error));
                    return;
                }

                _owner.EditStep(commandIndex, "Edit Choice Variables", command =>
                {
                    ChoiceEntry option = GetChoiceOption(command, optionIndex);
                    if (option == null || VariableAssignment.Format(option.Assignments) == VariableAssignment.Format(assignments))
                        return false;
                    option.Assignments = assignments;
                    return true;
                });
            });
            return setsField;
        }

        private Button BuildChoiceRemoveButton(int commandIndex, int optionIndex)
        {
            Button removeButton = new Button(() => _owner.EditStep(commandIndex, "Remove Choice Option", command =>
            {
                if (command is not CommandChoice choice || choice.Choices == null || choice.Choices.Count <= 1 ||
                    optionIndex >= choice.Choices.Count) return false;
                choice.Choices.RemoveAt(optionIndex);
                return true;
            }))
            {
                text = "X",
                tooltip = "Remove this option. Undo brings it back. To remove the last option, delete the step.",
            };
            removeButton.AddToClassList("scenario-editor__choice-remove");
            return removeButton;
        }

        internal bool AddChoiceOption(CommandChoice choice)
        {
            if (choice == null) return false;
            choice.Choices ??= new List<ChoiceEntry>();
            choice.Choices.Add(CreateChoiceOption(choice.Choices.Count > 0 ? choice.Choices[choice.Choices.Count - 1] : null));
            return true;
        }

        /// <summary>
        /// A text scenario cannot store an option without a destination, so a new option copies the
        /// previous one's, or points at this scenario until the writer picks one.
        /// </summary>
        private ChoiceEntry CreateChoiceOption(ChoiceEntry previous)
        {
            ChoiceEntry option = new ChoiceEntry { Label = "New option" };
            if (previous != null)
            {
                option.TargetType = previous.TargetType;
                option.SoScenarioId = previous.SoScenarioId;
                option.TextScenarioId = previous.TextScenarioId;
                return option;
            }

            bool isTextScenario = _owner.SelectedEntry?.SourceKind == ScenarioSourceKind.TextScenario;
            option.TargetType = isTextScenario ? ScenarioTargetType.TextScenario : ScenarioTargetType.SoScenario;
            if (isTextScenario) option.TextScenarioId = _owner.SelectedEntry.ScenarioId;
            return option;
        }

        /// <summary>Short plain description of when an option is available, such as "If Gold > 10, else greyed out".</summary>
        internal static string DescribeChoiceCondition(ChoiceEntry option)
        {
            if (option?.AvailabilityCondition != null && option.AvailabilityCondition.UsesExpression)
                return $"If {option.AvailabilityCondition.Expression.Trim()}, " +
                       (option.UnavailableBehavior == UnavailableChoiceBehavior.Hidden ? "else hidden" : "else greyed out");
            List<ScenarioCondition> conditions = option?.AvailabilityCondition?.Conditions;
            if (conditions == null || conditions.Count == 0) return "Always";
            List<string> parts = new List<string>();
            for (int conditionIndex = 0; conditionIndex < conditions.Count; conditionIndex++)
            {
                ScenarioCondition condition = conditions[conditionIndex];
                if (condition == null) continue;
                string part = DescribeCondition(condition);
                if (part != null) parts.Add(part);
            }

            if (parts.Count == 0) return "Always";
            string joined = string.Join(option.AvailabilityCondition.Mode == LogicMode.Any ? " or " : " and ", parts);
            string otherwise = option.UnavailableBehavior == UnavailableChoiceBehavior.Hidden ? "else hidden" : "else greyed out";
            return $"If {joined}, {otherwise}";
        }

        /// <summary>One condition in plain words, such as "Gold > 10"; null for an operator with no wording.</summary>
        private static string DescribeCondition(ScenarioCondition condition)
        {
            string key = string.IsNullOrWhiteSpace(condition.VariableKey) ? "(no variable)" : condition.VariableKey;
            string value = condition.CompareValue ?? string.Empty;
            switch (condition.Operator)
            {
                case ConditionOperator.IsTrue: return key;
                case ConditionOperator.IsFalse: return "not " + key;
                case ConditionOperator.Equals: return $"{key} is {value}";
                case ConditionOperator.NotEquals: return $"{key} is not {value}";
                case ConditionOperator.GreaterThan: return $"{key} > {value}";
                case ConditionOperator.LessThan: return $"{key} < {value}";
                default: return null;
            }
        }

        /// <summary>Stable colour per speaker ID, so each character's chip looks the same in every scenario.</summary>
        internal static Color GetSpeakerColor(string speakerId)
        {
            // FNV-1a instead of string.GetHashCode, which is not guaranteed stable between runs.
            uint hash = 2166136261;
            string id = (speakerId ?? string.Empty).ToUpperInvariant();
            for (int charIndex = 0; charIndex < id.Length; charIndex++)
            {
                hash ^= id[charIndex];
                hash *= 16777619;
            }

            return Color.HSVToRGB(hash % 360 / 360f, 0.5f, 0.55f);
        }

        private bool TryGetCharacter(string speakerId, out CharacterProfile character)
        {
            for (int characterIndex = 0; characterIndex < _characters.Count; characterIndex++)
            {
                if (!string.Equals(_characters[characterIndex].Id, speakerId, StringComparison.OrdinalIgnoreCase)) continue;
                character = _characters[characterIndex];
                return true;
            }

            character = null;
            return false;
        }

        private void ShowSpeakerMenu(int commandIndex, Rect anchor)
        {
            string currentSpeaker = (_owner.GetStepCommand(commandIndex) as CommandTextDialogue)?.SpeakerId;
            GenericMenu menu = new GenericMenu();
            for (int characterIndex = 0; characterIndex < _characters.Count; characterIndex++)
            {
                CharacterProfile character = _characters[characterIndex];
                string speakerId = character.Id;
                menu.AddItem(new GUIContent(ScenarioCharacterCatalog.MenuLabel(character)), string.Equals(currentSpeaker, speakerId, StringComparison.OrdinalIgnoreCase),
                    () => _owner.EditStep(commandIndex, "Change Speaker", command =>
                    {
                        if (command is not CommandTextDialogue dialogue || dialogue.SpeakerId == speakerId) return false;
                        dialogue.SpeakerId = speakerId;
                        return true;
                    }));
            }

            if (_characters.Count == 0) menu.AddDisabledItem(new GUIContent("No characters found in the Characters folder"));
            menu.DropDown(anchor);
        }

        private void ShowChoiceTargetMenu(int commandIndex, int optionIndex, Rect anchor)
        {
            ChoiceEntry current = GetChoiceOption(commandIndex, optionIndex);
            List<ScenarioProjectIndexEntry> targets = CollectChoiceTargets();
            GenericMenu menu = new GenericMenu();
            for (int targetIndex = 0; targetIndex < targets.Count; targetIndex++)
                AddChoiceTargetMenuItem(menu, targets[targetIndex], current, commandIndex, optionIndex);

            if (targets.Count == 0) menu.AddDisabledItem(new GUIContent("No other scenarios yet"));
            menu.DropDown(anchor);
        }

        /// <summary>Every scenario a choice option can lead to, sorted by name.</summary>
        private List<ScenarioProjectIndexEntry> CollectChoiceTargets()
        {
            List<ScenarioProjectIndexEntry> targets = new List<ScenarioProjectIndexEntry>();
            if (_owner.Index != null)
            {
                for (int entryIndex = 0; entryIndex < _owner.Index.Entries.Count; entryIndex++)
                {
                    ScenarioProjectIndexEntry entry = _owner.Index.Entries[entryIndex];
                    // An option that leads back to its own scenario is always a loop, so it is not offered.
                    if (!string.IsNullOrEmpty(entry.ScenarioId) &&
                        !string.Equals(entry.ScenarioId, _owner.SelectedEntry?.ScenarioId, StringComparison.Ordinal))
                        targets.Add(entry);
                }
            }

            targets.Sort((left, right) => string.Compare(left.ScenarioId, right.ScenarioId, StringComparison.OrdinalIgnoreCase));
            return targets;
        }

        private void AddChoiceTargetMenuItem(GenericMenu menu, ScenarioProjectIndexEntry target, ChoiceEntry current,
            int commandIndex, int optionIndex)
        {
            ScenarioTargetType targetType = target.SourceKind == ScenarioSourceKind.TextScenario
                ? ScenarioTargetType.TextScenario
                : ScenarioTargetType.SoScenario;
            string group = targetType == ScenarioTargetType.TextScenario ? "Text Scenarios/" : "Asset Scenarios/";
            bool isCurrent = current != null && current.TargetType == targetType &&
                             string.Equals(current.ResolvedTargetId, target.ScenarioId, StringComparison.Ordinal);
            string targetId = target.ScenarioId;
            menu.AddItem(new GUIContent(group + targetId), isCurrent,
                () => _owner.EditStep(commandIndex, "Change Choice Destination", command =>
                {
                    ChoiceEntry option = GetChoiceOption(command, optionIndex);
                    if (option == null) return false;
                    option.TargetType = targetType;
                    option.TextScenarioId = targetType == ScenarioTargetType.TextScenario ? targetId : null;
                    option.SoScenarioId = targetType == ScenarioTargetType.SoScenario ? targetId : null;
                    return true;
                }));
        }

        private ChoiceEntry GetChoiceOption(int commandIndex, int optionIndex)
        {
            return GetChoiceOption(_owner.GetStepCommand(commandIndex), optionIndex);
        }

        private static ChoiceEntry GetChoiceOption(CommandBase command, int optionIndex)
        {
            return command is CommandChoice { Choices: { } options } && optionIndex >= 0 && optionIndex < options.Count
                ? options[optionIndex]
                : null;
        }

        /// <summary>Enter keeps a delayed in-card text edit, Shift+Enter adds a line break, Esc restores the saved text.</summary>
        private static void RegisterInlineTextKeys(TextField field, Func<string> readSavedText)
        {
            field.RegisterCallback<KeyDownEvent>(evt =>
            {
                bool isEnter = evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter ||
                               evt.character == '\n' || evt.character == '\r';
                if (isEnter && !(evt.shiftKey && field.multiline))
                {
                    evt.StopImmediatePropagation();
                    field.Blur();
                    return;
                }

                if (evt.keyCode != KeyCode.Escape) return;
                evt.StopImmediatePropagation();
                field.SetValueWithoutNotify(readSavedText() ?? string.Empty);
                field.Blur();
            }, TrickleDown.TrickleDown);
        }

        private static bool IsBeingEdited(VisualElement field)
        {
            return field?.panel?.focusController?.focusedElement is VisualElement focused &&
                   (focused == field || field.Contains(focused));
        }
    }
}