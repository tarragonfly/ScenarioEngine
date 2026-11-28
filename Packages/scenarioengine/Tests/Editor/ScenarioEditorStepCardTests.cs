using System.Collections;
using System.IO;

using NUnit.Framework;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.TestTools;

namespace ScenarioEngine.Editor.Tests
{
    /// <summary>Editing steps on their cards and in the script, and adding, moving and deleting steps with undo.</summary>
    public sealed class ScenarioEditorStepCardTests : ScenarioEditorWindowTestBase
    {
        [Test]
        public void VisualEdits_KeepCardsInspectorAndCommandsWhileUpdatingSourceSpans()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            _window.TextBuffer.ApplyText("NAR: Old line\nNAR: Second line");
            _window.TextBuffer.Reparse();
            TextAsset baselineAsset = new TextAsset("NAR: Baseline");
            _created.Add(baselineAsset);
            _window.SetSelectedEntry(new ScenarioProjectIndexEntry
            {
                ScenarioId = "Intro",
                AssetPath = "Assets/Scenarios/Intro.scn",
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = baselineAsset,
            });
            _window.BindStepsPane(new ScrollView(ScrollViewMode.Vertical), new Label());
            _window.RebuildCommandArea();
            _window.ExpandAllCommands();
            ScrollView commandList = _window.CommandList;
            VisualElement firstCard = commandList.contentContainer[0];
            VisualElement stepFields = firstCard.Q<VisualElement>(className: ScenarioStepInspector.FieldsClass);
            SerializedObject serializedScenario = _window.StepInspector.SerializedScenario;
            CommandBase firstCommand = _window.TextBuffer.Commands[0];
            ((CommandTextDialogue)_window.TextBuffer.Commands[0]).DialogueLine = "X";

            _window.WriteStepEditToScript(0);
            Assert.That(commandList.contentContainer[0], Is.SameAs(firstCard), "Typing must not replace the focused card.");
            Assert.That(firstCard.Q<VisualElement>(className: ScenarioStepInspector.FieldsClass), Is.SameAs(stepFields));
            Assert.That(_window.StepInspector.SerializedScenario, Is.SameAs(serializedScenario));
            Assert.That(_window.TextBuffer.Commands[0], Is.SameAs(firstCommand));
            ((CommandTextDialogue)_window.TextBuffer.Commands[1]).DialogueLine = "Y";
            _window.WriteStepEditToScript(1);

            Assert.That(_window.TextBuffer.Document.Text, Is.EqualTo(_window.TextBuffer.Text),
                "The document must track the source before another span edit.");
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: X\nNAR: Y"));
            Assert.That(_window.TextBuffer.Document.Text, Is.EqualTo(_window.TextBuffer.Text));
            Assert.That(_window.TextBuffer.Commands[0], Is.SameAs(firstCommand));
        }

        [UnityTest]
        public IEnumerator AssetCardEdit_KeepsTheActiveCardAfterSemanticRefresh()
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = "AssetCardFocus";
            scenario.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Before edit" });
            try
            {
                _window.SetSelectedEntry(new ScenarioProjectIndexEntry
                {
                    ScenarioId = scenario.ScenarioId, SourceKind = ScenarioSourceKind.SoScenario, Asset = scenario,
                });
                _window.BindStepsPane(new ScrollView(ScrollViewMode.Vertical), new Label());
                _window.IndexRefresh = () => new ScenarioProjectIndex();
                _window.RebuildCommandArea();
                _window.ExpandAllCommands();
                ScrollView commandList = _window.CommandList;
                VisualElement card = commandList.contentContainer[0];
                SerializedObject serializedScenario = _window.StepInspector.SerializedScenario;
                ((CommandTextDialogue)scenario.Commands[0]).DialogueLine = "After edit";

                _window.HandleInlineCommandChanged(0);
                double refreshDeadline = EditorApplication.timeSinceStartup + 5d;
                while (_window.IsSemanticRefreshQueued && EditorApplication.timeSinceStartup < refreshDeadline)
                    yield return null;

                Assert.That(_window.IsSemanticRefreshQueued, Is.False);
                Assert.That(commandList.contentContainer[0], Is.SameAs(card));
                Assert.That(_window.StepInspector.SerializedScenario, Is.SameAs(serializedScenario));
                Assert.That(ReadCardLine(card), Is.EqualTo("After edit"));
            }
            finally
            {
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [UnityTest]
        public IEnumerator OpenCard_ShowsTheStepFieldsAndWritesAFieldEditToTheScript()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: First");
            ScrollView commandList = new ScrollView();
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            try
            {
                _window.RebuildCommandArea();
                Foldout card = (Foldout)commandList.contentContainer[0];
                card.value = true;
                VisualElement stepFields = card.Q<VisualElement>(className: ScenarioStepInspector.FieldsClass);
                Assert.That(stepFields, Is.Not.Null, "Opening a card adds its step fields.");
                TextField line = stepFields.Query<TextField>().Where(field => field.value == "First").First();
                Assert.That(line, Is.Not.Null, "The step fields show the line in a field bound to the step.");

                line.value = "Changed on the card";
                double editDeadline = EditorApplication.timeSinceStartup + 5d;
                while (_window.TextBuffer.Text != "NAR: Changed on the card" && EditorApplication.timeSinceStartup < editDeadline)
                {
                    simulate.FrameUpdate();
                    yield return null;
                }

                Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: Changed on the card"));
                Assert.That(card.Q<VisualElement>(className: ScenarioStepInspector.FieldsClass), Is.SameAs(stepFields),
                    "Typing in a step field must not replace the fields that have focus.");

                Undo.PerformUndo();
                Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: First"), "Undo puts the script back.");
            }
            finally
            {
                Undo.ClearUndo(_window.TextBuffer);
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [UnityTest]
        public IEnumerator FieldEditWithNoScriptForm_PutsTheStepBackAndKeepsTheCardOpen()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: First");
            ScrollView commandList = new ScrollView();
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            try
            {
                _window.RebuildCommandArea();
                ((Foldout)commandList.contentContainer[0]).value = true;
                FindStepField(commandList.contentContainer[0], "NAR").value = string.Empty;

                double rejectDeadline = EditorApplication.timeSinceStartup + 5d;
                while (_window.StepInspector.RejectedEditIndex != 0 && EditorApplication.timeSinceStartup < rejectDeadline)
                {
                    simulate.FrameUpdate();
                    yield return null;
                }

                Assert.That(_window.StepInspector.RejectedEditMessage, Is.EqualTo("Step 1 was not changed. A line needs a speaker."));
                Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: First"));
                simulate.FrameUpdate();
                Foldout cardAfterReject = (Foldout)commandList.contentContainer[0];
                Assert.That(cardAfterReject.value, Is.True);
                Assert.That(FindStepField(cardAfterReject, "NAR"), Is.Not.Null, "The card comes back open with the speaker from the script.");
            }
            finally
            {
                Undo.ClearUndo(_window.TextBuffer);
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [Test]
        public void FieldEdit_ReachesTheScriptBeforeTheCloseDecisionAndBeforeSave()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: First");
            ScrollView commandList = new ScrollView();
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            try
            {
                _window.RebuildCommandArea();
                ((Foldout)commandList.contentContainer[0]).value = true;
                simulate.FrameUpdate();

                FindStepField(commandList.contentContainer[0], "First").value = "Typed just before closing";
                Assert.That(_window.TryCloseTextBuffer(), Is.False, "The close decision sees the field edit as an unsaved change.");
                Assert.That(_closePromptCount, Is.EqualTo(1));
                Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: Typed just before closing"));

                FindStepField(commandList.contentContainer[0], "Typed just before closing").value = "Typed just before saving";
                Assert.That(_window.SaveTextScenario(), Is.True);
                Assert.That(_fileStore.LastWrittenText, Is.EqualTo("NAR: Typed just before saving"));
            }
            finally
            {
                Undo.ClearUndo(_window.TextBuffer);
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [Test]
        public void OpenCard_KeepsItsStepFieldsWhenTheStepListIsRebuilt()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: First\nNAR: Second");
            ScrollView commandList = new ScrollView();
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            try
            {
                _window.RebuildCommandArea();
                ((Foldout)commandList.contentContainer[0]).value = true;

                _window.InsertCommand(typeof(CommandTextDialogue), 2);
                simulate.FrameUpdate();

                Foldout cardAfterRebuild = (Foldout)commandList.contentContainer[0];
                Assert.That(cardAfterRebuild.value, Is.True);
                Assert.That(FindStepField(cardAfterRebuild, "First"), Is.Not.Null);
            }
            finally
            {
                Undo.ClearUndo(_window.TextBuffer);
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        private static TextField FindStepField(VisualElement card, string shownText)
        {
            VisualElement stepFields = card.Q<VisualElement>(className: ScenarioStepInspector.FieldsClass);
            return stepFields?.Query<TextField>().Where(field => field.value == shownText).First();
        }

        [Test]
        public void SourceTyping_UpdatesCommandsWithoutReplacingCardsHeaderOrFocusedSourceField()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn",
                "NAR: First line\nNAR: Second line");
            ScrollView commandList = new ScrollView();
            Label header = new Label();
            _window.BindStepsPane(commandList, header);
            _window.RebuildCommandArea();
            _window.ExpandAllCommands();
            VisualElement firstCard = commandList.contentContainer[0];
            VisualElement stepFields = firstCard.Q<VisualElement>(className: ScenarioStepInspector.FieldsClass);
            VisualElement nameRow = header[0];
            SerializedObject serializedScenario = _window.StepInspector.SerializedScenario;
            CreateSourceWindow();
            TextField source = _window.EditAsText.Field;
            rootVisualElement.Add(source);
            source.Focus();
            try
            {
                source.value = "NAR: Changed in source\nNAR: Second line";
                source.cursorIndex = 12;
                source.selectIndex = 12;
                _window.FlushPendingParse();

                Assert.That(commandList.contentContainer[0], Is.SameAs(firstCard));
                Assert.That(firstCard.Q<VisualElement>(className: ScenarioStepInspector.FieldsClass), Is.SameAs(stepFields));
                Assert.That(header[0], Is.SameAs(nameRow));
                Assert.That(ReadCardLine(firstCard), Is.EqualTo("Changed in source"));
                Assert.That(((CommandTextDialogue)buffer.Commands[0]).DialogueLine, Is.EqualTo("Changed in source"));
                Assert.That(_window.StepInspector.SerializedScenario, Is.Not.SameAs(serializedScenario),
                    "A raw parse replaces command instances, so the step fields must bind to the new commands.");
                Assert.That(_window.EditAsText.Field, Is.SameAs(source));
                Assert.That(source.cursorIndex, Is.EqualTo(12));
                VisualElement focused = source.panel.focusController.focusedElement as VisualElement;
                Assert.That(focused == source || source.Contains(focused), Is.True);

                source.value = "@delay time:0\nNAR: Second line";
                _window.FlushPendingParse();
                Assert.That(commandList.contentContainer[0], Is.SameAs(firstCard));
                Assert.That(buffer.Commands[0], Is.TypeOf<CommandDelay>());
                Assert.That(((Foldout)firstCard).text, Does.Contain("Delay"));
                Assert.That(firstCard.Q<TextField>(className: "scenario-editor__line-field"), Is.Null,
                    "A step that stops being dialogue drops its in-card line editor.");

                source.value += "\nNAR: Added line";
                _window.FlushPendingParse();
                Assert.That(commandList.contentContainer.childCount, Is.EqualTo(3),
                    "Structural source edits still update the command list.");
                Assert.That(ReadCardLine(commandList.contentContainer[2]), Is.EqualTo("Added line"));
                Assert.That(_window.TryCloseTextBuffer(), Is.False);
                Assert.That(_window.TextBuffer, Is.SameAs(buffer));
                Assert.That(buffer.Text, Is.EqualTo(source.value));
                Assert.That(buffer.IsDirty, Is.True);
                Assert.That(_fileStore.LastWrittenText, Is.Null);
            }
            finally
            {
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [Test]
        public void TextCardEdits_LineInsertAndDrag_RewriteOnlyTheirStepsAndUndo()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "# opening\nNAR: First\nNAR: Second");
            ScrollView commandList = new ScrollView();
            // Card fields only raise change events while attached to a panel.
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            _window.RebuildCommandArea();

            commandList.contentContainer[1].Q<TextField>(className: "scenario-editor__line-field").value = "Second, rewritten";
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("# opening\nNAR: First\nNAR: Second, rewritten"));

            Undo.IncrementCurrentGroup();
            _window.InsertCommand(typeof(CommandTextDialogue), 0);
            Assert.That(_window.TextBuffer.Text,
                Is.EqualTo("# opening\nNAR: New dialogue\nNAR: First\nNAR: Second, rewritten"),
                "A step inserted at the top goes below the opening comment.");

            Undo.IncrementCurrentGroup();
            _window.StepDragAndInsert.MoveStepToSlot(0, 3);
            Assert.That(_window.TextBuffer.Text,
                Is.EqualTo("# opening\nNAR: First\nNAR: Second, rewritten\nNAR: New dialogue"),
                "Dropping below the last step moves it to the end.");

            Undo.PerformUndo();
            Assert.That(_window.TextBuffer.Text,
                Is.EqualTo("# opening\nNAR: New dialogue\nNAR: First\nNAR: Second, rewritten"));
            Undo.ClearUndo(_window.TextBuffer);
        }

        [Test]
        public void TextChoiceCard_EditsOptionsAndRejectsAnEmptyLabel()
        {
            CreateTextBuffer("Market", "Assets/Scenarios/Market.scn",
                "@choice label:\"Buy\" target:\"Shop\" condition:\"Gold:GreaterThan:10\" logic:All unavailable:Hidden");
            ScrollView commandList = new ScrollView();
            // Card fields only raise change events while attached to a panel.
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            _window.RebuildCommandArea();
            VisualElement card = commandList.contentContainer[0];
            Assert.That(card.Q<Label>(className: "scenario-editor__choice-condition").text,
                Is.EqualTo("If Gold > 10, else hidden"));

            _window.EditStep(0, "Add Choice Option", command =>
            {
                ((CommandChoice)command).Choices.Add(new ChoiceEntry { Label = "Leave", TargetType = ScenarioTargetType.TextScenario, TextScenarioId = "Street" });
                return true;
            });
            Assert.That(_window.TextBuffer.Text, Does.EndWith("\n@choice label:\"Leave\" target:\"Street\""));
            Assert.That(card.Query<TextField>(className: "scenario-editor__choice-label").ToList(), Has.Count.EqualTo(2),
                "The card shows one row per option.");

            TextField firstLabel = card.Q<TextField>(className: "scenario-editor__choice-label");
            firstLabel.value = "Buy a map";
            Assert.That(_window.TextBuffer.Text, Does.StartWith("@choice label:\"Buy a map\" target:\"Shop\""));
            firstLabel.value = " ";
            Assert.That(firstLabel.value, Is.EqualTo("Buy a map"), "An empty option label has no script form.");
            Assert.That(_window.TextBuffer.Text, Does.StartWith("@choice label:\"Buy a map\""));
            Undo.ClearUndo(_window.TextBuffer);
        }

        [Test]
        public void AssetCardEdit_RecordsUndoOnTheScenarioAsset()
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = "AssetCardUndo";
            scenario.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Before edit" });
            try
            {
                _window.SetSelectedEntry(new ScenarioProjectIndexEntry
                {
                    ScenarioId = scenario.ScenarioId, SourceKind = ScenarioSourceKind.SoScenario, Asset = scenario,
                });
                ScrollView commandList = new ScrollView();
                rootVisualElement.Add(commandList);
                _window.BindStepsPane(commandList, null);
                _window.IndexRefresh = () => new ScenarioProjectIndex();
                _window.RebuildCommandArea();

                Undo.IncrementCurrentGroup();
                commandList.contentContainer[0].Q<TextField>(className: "scenario-editor__line-field").value = "After edit";
                Assert.That(((CommandTextDialogue)scenario.Commands[0]).DialogueLine, Is.EqualTo("After edit"));
                Assert.That(EditorUtility.IsDirty(scenario), Is.True);

                Undo.PerformUndo();
                Assert.That(((CommandTextDialogue)scenario.Commands[0]).DialogueLine, Is.EqualTo("Before edit"));
            }
            finally
            {
                Undo.ClearUndo(scenario);
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [Test]
        public void UnwritableFieldEdit_PutsTheStepBackAndExplainsOnTheCard()
        {
            const string source = "@choice label:\"Buy\" target:\"Shop\"";
            CreateTextBuffer("Market", "Assets/Scenarios/Market.scn", source);
            ScrollView commandList = new ScrollView();
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            try
            {
                _window.RebuildCommandArea();

                // An expanded-field edit that empties the label has no script form.
                ((CommandChoice)_window.TextBuffer.Commands[0]).Choices[0].Label = string.Empty;
                _window.WriteStepEditToScript(0);

                Assert.That(_window.TextBuffer.Text, Is.EqualTo(source));
                Assert.That(((CommandChoice)_window.TextBuffer.Commands[0]).Choices[0].Label, Is.EqualTo("Buy"),
                    "The step goes back to its script version instead of silently drifting from it.");
                Assert.That(commandList.contentContainer[0].Q<TextField>(className: "scenario-editor__choice-label").value,
                    Is.EqualTo("Buy"));
                Assert.That(_window.StepInspector.RejectedEditIndex, Is.EqualTo(0));
                Assert.That(_window.StepInspector.RejectedEditMessage,
                    Is.EqualTo("Step 1 was not changed. Every option needs some text for the player to read."));

                ((CommandChoice)_window.TextBuffer.Commands[0]).Choices[0].Label = "Buy a map";
                _window.WriteStepEditToScript(0);

                Assert.That(_window.TextBuffer.Text, Is.EqualTo("@choice label:\"Buy a map\" target:\"Shop\""));
                Assert.That(_window.StepInspector.RejectedEditIndex, Is.EqualTo(-1), "A written edit clears the message.");
            }
            finally
            {
                Undo.ClearUndo(_window.TextBuffer);
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [Test]
        public void OpenCards_FollowTheirStepsThroughInsertMoveDeleteAndUndo()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: First\nNAR: Second\nNAR: Third");
            ScrollView commandList = new ScrollView();
            // Foldouts only raise change events while attached to a panel.
            rootVisualElement.Add(commandList);
            _window.BindStepsPane(commandList, null);
            try
            {
                _window.RebuildCommandArea();
                ((Foldout)commandList.contentContainer[1]).value = true;

                Undo.IncrementCurrentGroup();
                _window.InsertCommand(typeof(CommandTextDialogue), 0);
                Assert.That(DescribeOpenCards(commandList), Is.EqualTo(new[] { "3: Second" }));

                Undo.IncrementCurrentGroup();
                _window.MoveCommandTo(2, 0);
                Assert.That(DescribeOpenCards(commandList), Is.EqualTo(new[] { "1: Second" }));

                Undo.IncrementCurrentGroup();
                _window.DeleteCommand(1);
                Assert.That(DescribeOpenCards(commandList), Is.EqualTo(new[] { "1: Second" }));

                Undo.PerformUndo();
                Assert.That(DescribeOpenCards(commandList), Is.EqualTo(new[] { "1: Second" }), "Undo Delete");
                Undo.PerformUndo();
                Assert.That(DescribeOpenCards(commandList), Is.EqualTo(new[] { "3: Second" }), "Undo Move");
                Undo.PerformRedo();
                Assert.That(DescribeOpenCards(commandList), Is.EqualTo(new[] { "1: Second" }), "Redo Move");
            }
            finally
            {
                Undo.ClearUndo(_window.TextBuffer);
                _window.StepInspector.CloseSerializedScenario();
            }
        }

        [Test]
        public void AssetStepAddMoveDelete_WaitForSaveChangesAndSupportUndo()
        {
            const string root = "Assets/__ScenarioStepListSaveTests";
            Assert.That(Directory.Exists(root), Is.False);
            AssetDatabase.CreateFolder("Assets", "__ScenarioStepListSaveTests");
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            string path = root + "/StepListSave.asset";
            try
            {
                scenario.ScenarioId = "StepListSave";
                scenario.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "First" });
                AssetDatabase.CreateAsset(scenario, path);
                string savedText = File.ReadAllText(path);
                ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
                {
                    ScenarioId = scenario.ScenarioId, AssetPath = path,
                    SourceKind = ScenarioSourceKind.SoScenario, Asset = scenario,
                };
                _window.SetSelectedEntry(entry);
                _window.BindStepsPane(new ScrollView(), null);
                _window.IndexRefresh = () =>
                {
                    ScenarioProjectIndex index = new ScenarioProjectIndex();
                    index.Entries.Add(entry);
                    return index;
                };

                Undo.IncrementCurrentGroup();
                _window.InsertCommand(typeof(CommandTextDialogue), 1);
                Undo.IncrementCurrentGroup();
                _window.MoveCommandTo(1, 0);
                Undo.IncrementCurrentGroup();
                _window.DeleteCommand(1);

                Assert.That(scenario.Commands, Has.Count.EqualTo(1));
                Assert.That(((CommandTextDialogue)scenario.Commands[0]).DialogueLine, Is.EqualTo("New dialogue"));
                Assert.That(EditorUtility.IsDirty(scenario), Is.True);
                Assert.That(File.ReadAllText(path), Is.EqualTo(savedText), "Only Save Changes writes the asset.");

                Undo.PerformUndo();
                Assert.That(scenario.Commands, Has.Count.EqualTo(2), "Undo brings the deleted step back.");

                _window.SaveSelectedScenario();
                Assert.That(EditorUtility.IsDirty(scenario), Is.False);
                Assert.That(File.ReadAllText(path), Is.Not.EqualTo(savedText));
            }
            finally
            {
                Undo.ClearUndo(scenario);
                _window.StepInspector.CloseSerializedScenario();
                AssetDatabase.DeleteAsset(root);
            }
        }
    }
}