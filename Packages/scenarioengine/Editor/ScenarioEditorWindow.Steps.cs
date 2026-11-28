using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    // The Steps pane: building step cards and the scenario header, and adding, deleting, moving and editing steps.
    public sealed partial class ScenarioEditorWindow
    {
        internal void RebuildCommandArea()
        {
            UpdateSaveButtonState();
            if (_commandList == null) return;
            _commandCards.Clear();
            _commandList.Clear();
            UnityEngine.Object shownScenario = _selectedEntry?.Asset;
            OpenStepCards.ResetForScenario(shownScenario);

            if (_addCommandMenu != null) _addCommandMenu.menu.ClearItems();

            if (_selectedEntry == null)
            {
                ShowNoScenarioSelected();
                return;
            }

            ParsePendingText();
            if (_addCommandMenu != null) _addCommandMenu.SetEnabled(true);
            bool isTextScenario = _selectedEntry.SourceKind == ScenarioSourceKind.TextScenario;
            if (_editSourceButton != null)
                _editSourceButton.style.display = isTextScenario ? DisplayStyle.Flex : DisplayStyle.None;
            PopulateAddCommandMenu();
            BuildScenarioHeader();
            StepCardFields.LoadCharacters();
            IReadOnlyList<CommandBase> commands = GetSelectedCommands();
            if (_selectedCommandIndex >= commands.Count) _selectedCommandIndex = -1;
            StepInspector.OpenSerializedScenario();
            for (int commandIndex = 0; commandIndex < commands.Count; commandIndex++)
            {
                _commandList.Add(BuildCommandCard(commandIndex, commands[commandIndex]));
            }

            if (commands.Count == 0)
            {
                Label empty = new Label("This scenario is empty. Use Add Command to write the first line.");
                empty.AddToClassList("scenario-editor__hint");
                _commandList.Add(empty);
            }

            FocusNewDialogueLine();
            TestPlay.UpdatePreviewSourceLabel();
        }

        /// <summary>Shows the Steps pane with nothing to edit until a scenario is picked.</summary>
        private void ShowNoScenarioSelected()
        {
            if (_selectionLabel != null)
            {
                _selectionLabel.Clear();
                _selectionLabel.text = "Pick a scenario on the left to start writing.";
            }

            _unsavedMarker = null;
            if (_addCommandMenu != null) _addCommandMenu.SetEnabled(false);
            if (_editSourceButton != null) _editSourceButton.style.display = DisplayStyle.None;
            StepInspector.CloseSerializedScenario();
        }

        /// <summary>A dialogue step added from the editor opens with its line selected, ready to type over.</summary>
        private void FocusNewDialogueLine()
        {
            int stepIndex = _newLineFocusIndex;
            _newLineFocusIndex = -1;
            if (stepIndex < 0 || stepIndex >= _commandCards.Count) return;
            Foldout card = _commandCards[stepIndex];
            if (card.userData is not ScenarioStepCardFields.StepCardControls { LineField: { } lineField }) return;
            lineField.schedule.Execute(() =>
            {
                _commandList?.ScrollTo(card);
                lineField.Focus();
                lineField.SelectAll();
            });
        }

        internal Foldout BuildCommandCard(int commandIndex, CommandBase command)
        {
            int capturedIndex = commandIndex;
            Foldout card = new Foldout
            {
                value = OpenStepCards.Indexes.Contains(commandIndex),
            };
            card.AddToClassList("scenario-editor__step");
            ApplyCardBorder(card, capturedIndex == _selectedCommandIndex);
            card.RegisterCallback<PointerDownEvent>(_ => SelectCommandCard(capturedIndex));
            card.RegisterValueChangedCallback(evt =>
            {
                if (evt.target != card) return;
                if (evt.newValue) OpenStepCards.Indexes.Add(capturedIndex);
                else OpenStepCards.Indexes.Remove(capturedIndex);
                if (evt.newValue && command != null) StepInspector.Attach(card, capturedIndex);
            });
            card.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("Move Up", _ => MoveCommand(capturedIndex, -1));
                evt.menu.AppendAction("Move Down", _ => MoveCommand(capturedIndex, 1));
                evt.menu.AppendAction("Test From This Step", _ => PreviewFromCommand(capturedIndex));
                evt.menu.AppendSeparator();
                evt.menu.AppendAction("Delete Step", _ => DeleteCommand(capturedIndex));
            }));

            // Title row: drag grip, expand arrow with the step number, in-card editor, actions.
            // The Foldout's own toggle moves into this row so long lines can wrap beside it.
            VisualElement header = new VisualElement();
            header.AddToClassList("scenario-editor__step-header");
            header.Add(StepDragAndInsert.CreateGrip(capturedIndex));
            header.Add(card.Q<Toggle>(className: Foldout.toggleUssClassName));
            VisualElement inlineEditor = new VisualElement();
            inlineEditor.AddToClassList("scenario-editor__step-inline");
            header.Add(inlineEditor);
            VisualElement actions = new VisualElement();
            actions.AddToClassList("scenario-editor__step-actions");
            actions.Add(CreateStepActionButton("Test", "Test the scenario from this step.", () => PreviewFromCommand(capturedIndex)));
            actions.Add(CreateStepActionButton("Delete", "Delete this step. Undo brings it back.", () => DeleteCommand(capturedIndex)));
            header.Add(actions);
            card.hierarchy.Insert(0, header);

            VisualElement choiceOptions = new VisualElement();
            choiceOptions.AddToClassList("scenario-editor__choice-options");
            card.hierarchy.Insert(1, choiceOptions);

            if (capturedIndex == 0) card.hierarchy.Add(StepDragAndInsert.CreateInsertHandle(0, "scenario-editor__step-insert--above"));
            card.hierarchy.Add(StepDragAndInsert.CreateInsertHandle(capturedIndex + 1, "scenario-editor__step-insert--below"));

            card.userData = new ScenarioStepCardFields.StepCardControls { InlineEditor = inlineEditor, ChoiceOptions = choiceOptions };
            StepCardFields.Refresh(card, capturedIndex, command);
            if (card.value && command != null) StepInspector.Attach(card, capturedIndex);
            _commandCards.Add(card);
            return card;
        }

        private static Button CreateStepActionButton(string text, string tooltip, Action action)
        {
            Button button = new Button(action) { text = text, tooltip = tooltip };
            button.AddToClassList("scenario-editor__step-action");
            return button;
        }

        internal CommandBase GetStepCommand(int commandIndex)
        {
            IReadOnlyList<CommandBase> commands = GetSelectedCommands();
            return commandIndex >= 0 && commandIndex < commands.Count ? commands[commandIndex] : null;
        }

        /// <summary>
        /// Applies an edit made on a step card. <paramref name="edit"/> returns false when nothing changed.
        /// Asset scenarios record Undo before the change; text scenarios record it with the script update.
        /// </summary>
        internal void EditStep(int commandIndex, string undoName, Func<CommandBase, bool> edit)
        {
            ParsePendingText();
            CommandBase command = GetStepCommand(commandIndex);
            if (command == null || !StepCardFields.CanEditOnCard(command)) return;
            UnityEngine.Object asset = _selectedEntry.SourceKind == ScenarioSourceKind.SoScenario ? _selectedEntry.Asset : null;
            if (asset != null) Undo.RecordObject(asset, undoName);
            if (!edit(command)) return;
            HandleInlineCommandChanged(commandIndex);
            if (asset == null) return;
            // The asset path refreshes on a delayed semantic pass; show the edit on the card now.
            if (commandIndex < _commandCards.Count) StepCardFields.Refresh(_commandCards[commandIndex], commandIndex, command);
        }

        internal static string GetStepKindClass(CommandBase command)
        {
            if (command is CommandChoice) return "scenario-editor__step--choice";
            if (command is CommandTextDialogue) return "scenario-editor__step--dialogue";
            if (command == null ||
                !ScenarioCommandCatalog.TryGetDescriptor(command.GetType(), out ScenarioCommandDescriptor descriptor) ||
                string.IsNullOrEmpty(descriptor.MenuPath))
                return "scenario-editor__step--other";
            string category = descriptor.MenuPath.Split('/')[0].Trim().ToLowerInvariant();
            return $"scenario-editor__step--{category}";
        }

        internal static string BuildCommandSummary(int commandIndex, CommandBase command,
            IReadOnlyDictionary<string, string> characterNames = null)
        {
            string prefix = $"{commandIndex + 1}. ";
            if (command == null) return prefix + "(empty step)";
            switch (command)
            {
                case CommandTextDialogue dialogue:
                    string speaker = dialogue.SpeakerId ?? string.Empty;
                    if (characterNames != null && characterNames.TryGetValue(speaker, out string displayName))
                        speaker = displayName;
                    return prefix + $"{speaker}: {TrimSummary(dialogue.DialogueLine)}";
                case CommandChoice choice:
                    return prefix + SummarizeChoiceOptions(choice);
                default:
                    return prefix + TrimSummary(command.ToString());
            }
        }

        /// <summary>The option texts joined for a closed choice card's title.</summary>
        private static string SummarizeChoiceOptions(CommandChoice choice)
        {
            List<string> labels = new List<string>();
            if (choice.Choices != null)
            {
                for (int optionIndex = 0; optionIndex < choice.Choices.Count; optionIndex++)
                {
                    string label = choice.Choices[optionIndex]?.Label;
                    if (!string.IsNullOrWhiteSpace(label)) labels.Add(label.Trim());
                }
            }

            return labels.Count == 0
                ? "Choice (no options yet)"
                : "Choice: " + TrimSummary(string.Join(" / ", labels));
        }

        internal static string TrimSummary(string value)
        {
            string singleLine = (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            const int maxLength = 90;
            if (singleLine.Length <= maxLength) return singleLine;
            return singleLine.Substring(0, maxLength - 3).TrimEnd() + "...";
        }

        internal void SelectCommandCard(int commandIndex)
        {
            _selectedCommandIndex = commandIndex;
            for (int cardIndex = 0; cardIndex < _commandCards.Count; cardIndex++)
            {
                ApplyCardBorder(_commandCards[cardIndex], cardIndex == commandIndex);
            }
        }

        internal static void ApplyCardBorder(Foldout card, bool selected)
        {
            card.EnableInClassList("scenario-editor__step--selected", selected);
        }

        internal void ExpandAllCommands()
        {
            for (int cardIndex = 0; cardIndex < _commandCards.Count; cardIndex++)
            {
                OpenStepCards.Indexes.Add(cardIndex);
                _commandCards[cardIndex].value = true;
            }
        }

        internal void CollapseAllCommands()
        {
            OpenStepCards.Indexes.Clear();
            for (int cardIndex = 0; cardIndex < _commandCards.Count; cardIndex++)
            {
                _commandCards[cardIndex].value = false;
            }
        }

        internal void BuildScenarioHeader()
        {
            if (_selectionLabel == null) return;
            _selectionLabel.Clear();
            _selectionLabel.text = string.Empty;
            VisualElement row = new VisualElement();
            row.AddToClassList("scenario-editor__row");
            TextField name = new TextField
            {
                value = _selectedEntry.ScenarioId,
                isDelayed = true,
                tooltip = "Scenario name. Renaming also updates links from other scenarios.",
            };
            name.AddToClassList("scenario-editor__scenario-name");
            name.RegisterValueChangedCallback(evt => RenameSelectedScenario(evt.newValue, name));
            row.Add(name);
            _unsavedMarker = new Label("Unsaved changes");
            _unsavedMarker.AddToClassList("scenario-editor__unsaved");
            row.Add(_unsavedMarker);
            Label kind = new Label(_selectedEntry.SourceKind == ScenarioSourceKind.TextScenario ? "Text scenario" : "Asset scenario");
            kind.AddToClassList("scenario-editor__kind");
            kind.tooltip = _selectedEntry.SourceKind == ScenarioSourceKind.TextScenario
                ? "Stored as a script file. Edit steps here or the whole script with Edit as Text."
                : "Stored as a Unity asset. Edits support Undo; Save Changes writes them to disk.";
            row.Add(kind);
            Button showInProject = new Button(() => EditorGUIUtility.PingObject(_selectedEntry.Asset)) { text = "Show in Project" };
            showInProject.tooltip = "Highlight this scenario's file in the Project window.";
            row.Add(showInProject);
            _selectionLabel.Add(row);
            if (ShowTechnicalDetails)
            {
                Label path = new Label(_selectedEntry.AssetPath);
                path.AddToClassList("scenario-editor__hint");
                _selectionLabel.Add(path);
            }

            _conflictBanner = new VisualElement();
            _conflictBanner.style.marginTop = 2f;
            _selectionLabel.Add(_conflictBanner);
            RebuildConflictBanner();
            UpdateStatusLabel();
        }

        internal void HandleInlineCommandChanged(int commandIndex)
        {
            if (_selectedEntry.SourceKind == ScenarioSourceKind.SoScenario)
            {
                try { ScenarioStableIds.RepairAsset(_selectedEntry.Asset as SoScenario); }
                catch (Exception exception) { Debug.LogError("[ScenarioEditorWindow] " + exception.Message); }
                EditorUtility.SetDirty(_selectedEntry.Asset);
                UpdateSaveButtonState();
                ScenarioProjectIndex.Invalidate();
                QueueSemanticRefresh();
            }
            else
            {
                WriteStepEditToScript(commandIndex);
            }

            StepInspector.RememberHandledContent(commandIndex);
        }

        internal void WriteStepEditToScript(int commandIndex)
        {
            if (_textBuffer == null || commandIndex < 0) return;
            ParsePendingText();
            if (commandIndex >= _textBuffer.Commands.Count) return;
            CommandBase edited = _textBuffer.Commands[commandIndex];
            ScenarioTextDocument probe = null;
            string updatedText = null;
            if (ScenarioCommandTextFormatter.TryFormat(edited, out string commandText) &&
                ScenarioTextDocumentEditor.TryReplaceCommand(_textBuffer.Document, commandIndex, commandText,
                    out updatedText))
                probe = ScenarioTextParser.ParseDocument(updatedText, _selectedEntry.ScenarioId);
            if (probe == null || probe.Commands.Count != _textBuffer.Commands.Count ||
                !ScenarioCommandTextFormatter.CanRoundTrip(edited))
            {
                RejectStepEdit(commandIndex, edited);
                return;
            }

            StepInspector.ForgetRejectedEdit();
            RecordTextEdit("Edit Text Scenario Command");
            _textBuffer.ApplyVisualCommandEdit(probe);
            UpdateUnsavedState();
            EditAsText.Field?.SetValueWithoutNotify(updatedText);
            _parsePending = false;
            _parseScheduled?.Pause();
            RefreshWorkingBufferSemantics();
            RefreshCommandSummaries();
            RebuildTextDiagnostics();
            Links.Rebuild();
            Search.Rebuild();
            UpdateStatusLabel();
            TestPlay.UpdatePreviewSourceLabel();
            if (_textEditorWindow != null) _textEditorWindow.RefreshChrome();
            ScheduleRecoverySnapshot();
        }

        /// <summary>
        /// Puts a text scenario step back to its script version when an edit cannot be written to the
        /// script, so the card never shows a change the file will not keep. The reason stays on the card.
        /// </summary>
        private void RejectStepEdit(int commandIndex, CommandBase edited)
        {
            string message = $"Step {commandIndex + 1} was not changed. {DescribeUnwritableStep(edited)}";
            _parsePending = true;
            FlushPendingParse();
            StepInspector.CloseSerializedScenario();
            RebuildCommandArea();
            // Set after the reparse above, which clears any earlier message.
            StepInspector.ShowRejectedEdit(commandIndex, message);
            ShowNotification(new GUIContent(message));
        }

        internal static string DescribeUnwritableStep(CommandBase command)
        {
            const string noScriptForm = "Some settings in this step have no script form. Use Edit as Text to change them.";
            switch (command)
            {
                case CommandTextDialogue dialogue when string.IsNullOrWhiteSpace(dialogue.SpeakerId):
                    return "A line needs a speaker.";
                case CommandTextDialogue dialogue when DescribePlaceholderProblem(dialogue.DialogueLine) is string problem:
                    return problem;
                case CommandChoice choice:
                    return DescribeUnwritableChoice(choice.Choices) ?? noScriptForm;
                case CommandSetVariable { Assignments: null or { Count: 0 } }:
                    return "Add at least one variable to set.";
                case CommandSetVariable:
                    return "Each variable to set needs a valid name and a value that matches its kind, such as HasMap=true or Gold-=10.";
                case CommandGoToTextScenario { TargetTextScenarioId: null or "" }:
                case CommandNestTextScenario { TargetTextScenarioId: null or "" }:
                    return "Pick the scenario it leads to.";
                case CommandSetGameObject { TargetName: null or "" }:
                    return "Enter the name of the object to show or hide.";
                case CommandBranchBase:
                    return "A branch needs a valid condition (a variable, or an expression without random()), and at least one scenario to go to.";
                default:
                    return noScriptForm;
            }
        }

        /// <summary>Plain reason a choice's options cannot be written to script; null when no option explains it.</summary>
        private static string DescribeUnwritableChoice(List<ChoiceEntry> options)
        {
            if (options == null || options.Count == 0) return "A choice needs at least one option.";
            for (int optionIndex = 0; optionIndex < options.Count; optionIndex++)
            {
                string reason = DescribeUnwritableChoiceOption(options[optionIndex]);
                if (reason != null) return reason;
            }

            return null;
        }

        private static string DescribeUnwritableChoiceOption(ChoiceEntry option)
        {
            if (option == null) return null;
            if (string.IsNullOrEmpty(option.Label)) return "Every option needs some text for the player to read.";
            if (string.IsNullOrEmpty(option.ResolvedTargetId)) return "Every option needs a scenario it leads to.";
            string placeholderProblem = DescribePlaceholderProblem(option.Label) ?? DescribePlaceholderProblem(option.UnavailableReason);
            if (placeholderProblem != null) return placeholderProblem;
            List<ScenarioCondition> conditions = option.AvailabilityCondition?.Conditions;
            if (conditions != null && conditions.Exists(condition => condition != null && string.IsNullOrEmpty(condition.VariableKey)))
                return "Every condition on an option needs a variable.";
            if (option.AvailabilityCondition != null && option.AvailabilityCondition.UsesExpression)
                return "An option's condition needs to be a valid expression without random(), and not also have a condition list.";
            if (option.Assignments != null && option.Assignments.Count > 0)
                return "An option's variable writes need valid names and values, such as HasMap=true or Gold-=10.";
            return null;
        }

        private static string DescribePlaceholderProblem(string text)
        {
            return ScenarioPlaceholderText.TryParse(text, out _, out ScenarioExpressionError error) ? null : error.Message;
        }

        internal void RefreshCommandSummaries()
        {
            if (_commandList == null) return;
            IReadOnlyList<CommandBase> commands = GetSelectedCommands();
            if (commands.Count != _commandCards.Count)
            {
                RebuildCommandArea();
                return;
            }

            StepInspector.OpenSerializedScenario();
            for (int commandIndex = 0; commandIndex < commands.Count; commandIndex++)
            {
                StepCardFields.Refresh(_commandCards[commandIndex], commandIndex, commands[commandIndex]);
                StepInspector.Refresh(_commandCards[commandIndex], commandIndex);
            }
        }

        internal void QueueSemanticRefresh()
        {
            if (_semanticRefreshQueued) return;
            _semanticRefreshQueued = true;
            EditorApplication.delayCall += () =>
            {
                _semanticRefreshQueued = false;
                if (this == null || string.IsNullOrWhiteSpace(_selectedScenarioId)) return;
                ScenarioProjectIndex.Invalidate();
                _index = IndexRefresh();
                if (_index.TryGetEntry(_selectedScenarioId, out ScenarioProjectIndexEntry selected))
                    _selectedEntry = selected;
                RefreshCommandSummaries();
                Links.Rebuild();
                Problems.Rebuild();
                Search.Rebuild(rebuildUnfilteredTree: true);
                UpdateStatusLabel();
            };
        }

        internal void PopulateAddCommandMenu()
        {
            if (_selectedEntry == null || _addCommandMenu == null) return;
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                ScenarioCommandDescriptor descriptor = descriptors[descriptorIndex];
                if (_selectedEntry.SourceKind == ScenarioSourceKind.TextScenario && !descriptor.SupportsText)
                    continue;
                AddMenuCommand(descriptor.MenuPath, descriptor.Type);
            }
        }

        internal void AddMenuCommand(string name, Type type)
        {
            _addCommandMenu.menu.AppendAction(name, _ => AddCommand(type));
        }

        /// <summary>Add Command menu: inserts after the selected step, or at the end when nothing is selected.</summary>
        internal void AddCommand(Type type)
        {
            ParsePendingText();
            InsertCommand(type, _selectedCommandIndex >= 0 ? _selectedCommandIndex + 1 : GetSelectedCommands().Count);
        }

        /// <summary>Inserts a new step so it becomes step number <paramref name="insertIndex"/> (0-based) and selects it.</summary>
        internal void InsertCommand(Type type, int insertIndex)
        {
            if (_selectedEntry == null) return;
            if (Activator.CreateInstance(type) is not CommandBase command)
            {
                Debug.LogError($"[ScenarioEditorWindow] Could not create command '{type.Name}'.");
                return;
            }

            if (command is CommandTextDialogue dialogue)
            {
                dialogue.SpeakerId = "NAR";
                dialogue.DialogueLine = "New dialogue";
            }

            if (command is CommandChoice choice) StepCardFields.AddChoiceOption(choice);

            if (_selectedEntry.SourceKind == ScenarioSourceKind.SoScenario)
            {
                SoScenario scenario = _selectedEntry.Asset as SoScenario;
                if (scenario == null) return;
                Undo.RecordObject(scenario, "Add Scenario Command");
                scenario.Commands ??= new List<CommandBase>();
                insertIndex = Mathf.Clamp(insertIndex, 0, scenario.Commands.Count);
                scenario.Commands.Insert(insertIndex, command);
                EditorUtility.SetDirty(scenario);
                _selectedCommandIndex = insertIndex;
                if (command is CommandTextDialogue) _newLineFocusIndex = insertIndex;
                OpenStepCards.ShiftForStepChange(-1, insertIndex);
                MarkAssetUnsavedAndRefresh(scenario);
                return;
            }

            CreateTextBuffer();
            ParsePendingText();
            if (!ScenarioCommandTextFormatter.TryFormat(command, out string commandText))
            {
                ShowNotification(new GUIContent($"{type.Name} has no text serializer. The source was not changed."));
                return;
            }

            insertIndex = Mathf.Clamp(insertIndex, 0, _textBuffer.Commands.Count);
            RecordTextEdit("Add Scenario Command");
            if (!ScenarioTextDocumentEditor.TryInsertCommandAt(_textBuffer.Document, insertIndex, commandText,
                    out string text)) return;
            List<CommandBase> insertedCommands = new List<CommandBase>(_textBuffer.Commands);
            insertedCommands.Insert(insertIndex, command);
            _textBuffer.ApplyCommandText(text, insertedCommands);
            UpdateUnsavedState();
            _selectedCommandIndex = insertIndex;
            if (command is CommandTextDialogue) _newLineFocusIndex = insertIndex;
            OpenStepCards.ShiftForStepChange(-1, insertIndex);
            RefreshTextViews();
        }

        internal void DeleteCommand(int commandIndex)
        {
            if (_selectedEntry == null) return;
            if (_selectedEntry.SourceKind == ScenarioSourceKind.SoScenario)
            {
                SoScenario scenario = _selectedEntry.Asset as SoScenario;
                if (scenario == null || commandIndex < 0 || commandIndex >= scenario.Commands.Count) return;
                Undo.RecordObject(scenario, "Delete Scenario Command");
                scenario.Commands.RemoveAt(commandIndex);
                EditorUtility.SetDirty(scenario);
                _selectedCommandIndex = Math.Min(commandIndex, scenario.Commands.Count - 1);
                OpenStepCards.ShiftForStepChange(commandIndex, -1);
                MarkAssetUnsavedAndRefresh(scenario);
                return;
            }

            CreateTextBuffer();
            ParsePendingText();
            RecordTextEdit("Delete Scenario Command");
            if (!ScenarioTextDocumentEditor.TryRemoveCommand(_textBuffer.Document, commandIndex, out string text)) return;
            List<CommandBase> remainingCommands = new List<CommandBase>(_textBuffer.Commands);
            remainingCommands.RemoveAt(commandIndex);
            _textBuffer.ApplyCommandText(text, remainingCommands);
            UpdateUnsavedState();
            _selectedCommandIndex = Math.Min(commandIndex, _textBuffer.Commands.Count - 1);
            if (_selectedCommandIndex < 0) _selectedCommandIndex = -1;
            OpenStepCards.ShiftForStepChange(commandIndex, -1);
            RefreshTextViews();
        }

        internal void MoveCommand(int commandIndex, int offset)
        {
            MoveCommandTo(commandIndex, commandIndex + offset);
        }

        internal void PreviewFromCommand(int commandIndex)
        {
            _selectedCommandIndex = commandIndex;
            TestPlay.PlayFromSelectedCommand();
        }

        /// <summary>Moves a step so it ends up at <paramref name="destination"/>, keeping it selected.</summary>
        internal void MoveCommandTo(int commandIndex, int destination)
        {
            if (_selectedEntry == null) return;
            ParsePendingText();
            IReadOnlyList<CommandBase> commands = GetSelectedCommands();
            if (commandIndex < 0 || commandIndex >= commands.Count || destination < 0 || destination >= commands.Count ||
                destination == commandIndex) return;
            _selectedCommandIndex = commandIndex;
            if (_selectedEntry.SourceKind == ScenarioSourceKind.SoScenario)
            {
                SoScenario scenario = _selectedEntry.Asset as SoScenario;
                if (scenario == null) return;
                Undo.RecordObject(scenario, "Move Scenario Command");
                CommandBase moving = scenario.Commands[commandIndex];
                scenario.Commands.RemoveAt(commandIndex);
                scenario.Commands.Insert(destination, moving);
                EditorUtility.SetDirty(scenario);
                _selectedCommandIndex = destination;
                OpenStepCards.ShiftForStepChange(commandIndex, destination);
                MarkAssetUnsavedAndRefresh(scenario);
                return;
            }

            CreateTextBuffer();
            RecordTextEdit("Move Scenario Command");
            if (!ScenarioTextDocumentEditor.TryMoveCommand(_textBuffer.Document, commandIndex, destination,
                    out string text)) return;
            List<CommandBase> movedCommands = new List<CommandBase>(_textBuffer.Commands);
            CommandBase moved = movedCommands[commandIndex];
            movedCommands.RemoveAt(commandIndex);
            movedCommands.Insert(destination, moved);
            _textBuffer.ApplyCommandText(text, movedCommands);
            UpdateUnsavedState();
            _selectedCommandIndex = destination;
            OpenStepCards.ShiftForStepChange(commandIndex, destination);
            RefreshTextViews();
        }

        internal IReadOnlyList<CommandBase> GetSelectedCommands()
        {
            if (_selectedEntry == null) return Array.Empty<CommandBase>();
            if (_selectedEntry.SourceKind == ScenarioSourceKind.SoScenario)
            {
                SoScenario scenario = _selectedEntry.Asset as SoScenario;
                if (scenario != null && scenario.Commands != null) return scenario.Commands;
                return Array.Empty<CommandBase>();
            }

            if (_textBuffer == null) return _selectedEntry.Commands;
            return _textBuffer.Commands;
        }
    }
}