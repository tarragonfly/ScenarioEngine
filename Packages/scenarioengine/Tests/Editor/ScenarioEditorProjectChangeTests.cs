using System.Collections.Generic;

using NUnit.Framework;

using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;

namespace ScenarioEngine.Editor.Tests
{
    /// <summary>Keeping the open scenario, tree and project search right when files change outside the editor.</summary>
    public sealed class ScenarioEditorProjectChangeTests : ScenarioEditorWindowTestBase
    {
        [Test]
        public void HandleProjectChanged_ExternalEdit_KeepsThreeVersionsUntilChoice()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            buffer.ApplyText("NAR: Local");
            _window.UpdateUnsavedState();
            _fileStore.SetDiskText("guid-intro", "NAR: Disk version");

            _window.ApplyProjectChange();

            Assert.That(_conflictPromptCount, Is.EqualTo(1));
            Assert.That(buffer.SourceText, Is.EqualTo("NAR: Baseline"));
            Assert.That(buffer.Text, Is.EqualTo("NAR: Local"));
            Assert.That(buffer.DiskText, Is.EqualTo("NAR: Disk version"));
            Assert.That(buffer.HasExternalConflict, Is.True);
        }

        [Test]
        public void WorkingBuffer_AfterSourceEdit_CardsAndSearchUseBufferText()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn",
                "NAR: Saved line");
            ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
            {
                ScenarioId = "Intro",
                AssetPath = "Assets/Scenarios/Intro.scn",
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = buffer,
                SourceText = "NAR: Saved line",
            };
            _window.SetSelectedEntry(entry);
            buffer.ApplyText("NAR: Fresh dragon line\n@set courage=1");
            _window.SynchronizeTextCommands();

            IReadOnlyList<CommandBase> commands = _window.GetSelectedCommands();
            List<ScenarioSearchResult> search = ScenarioSearch.Search("Fresh dragon", new ScenarioProjectIndex(),
                buffer);
            ScenarioTextAnalysis references = ScenarioSemanticAnalyzer.AnalyzeCommands(buffer.Commands);

            Assert.That(commands, Has.Count.EqualTo(2), "Cards rebuild from the working buffer.");
            Assert.That(((CommandTextDialogue)commands[0]).DialogueLine, Is.EqualTo("Fresh dragon line"));
            Assert.That(search, Has.Exactly(1).Matches<ScenarioSearchResult>(r => r.FromWorkingBuffer));
            Assert.That(references.References, Is.Empty);
            Assert.That(buffer.Commands[1], Is.InstanceOf<CommandSetVariable>());
        }

        [Test]
        public void ApplyProjectChange_RenamedAsset_UpdatesIdentityAndKeepsDirtyText()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            _fileStore.AddScenario("guid-intro", "Assets/Scenarios/Renamed.scn", "NAR: Hello");

            _window.ApplyProjectChange();

            Assert.That(buffer.ScenarioId, Is.EqualTo("Renamed"));
            Assert.That(_window.SelectedScenarioId, Is.EqualTo("Renamed"));
            Assert.That(buffer.AssetGuid, Is.EqualTo("guid-intro"), "Identity follows the asset, not the name.");
            Assert.That(buffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(buffer.IsDirty, Is.True);
        }

        [Test]
        public void ApplyProjectChange_MovedCleanAsset_ReloadsDiskContent()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _fileStore.AddScenario("guid-intro", "Assets/Scenarios/Moved.scn", "NAR: moved content");

            _window.ApplyProjectChange();

            Assert.That(buffer.AssetPath, Is.EqualTo("Assets/Scenarios/Moved.scn"));
            Assert.That(buffer.Text, Is.EqualTo("NAR: moved content"));
            Assert.That(buffer.IsDirty, Is.False);
        }

        [Test]
        public void ApplyProjectChange_DeletedAssetThenCancel_KeepsOrphanBufferUsable()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            _fileStore.RemoveScenario("guid-intro");

            _window.ApplyProjectChange();

            Assert.That(_missingPromptCount, Is.EqualTo(1), "Deletion runs Save As / Discard / Cancel.");
            Assert.That(_window.TextBuffer, Is.SameAs(buffer), "Cancel keeps the orphan buffer usable.");
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
            Assert.That(_fileStore.LastWrittenPath, Is.Null, "Cancel must never recreate the old path.");
        }

        [Test]
        public void ApplyProjectChange_DeleteThenRecreateSamePath_DoesNotAttachDirtyTextToNewAsset()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            _fileStore.RemoveScenario("guid-intro");
            _fileStore.AddScenario("guid-new", "Assets/Scenarios/Intro.scn", "NAR: replacement asset");

            _window.ApplyProjectChange();

            Assert.That(_missingPromptCount, Is.EqualTo(1));
            Assert.That(_window.TextBuffer.AssetGuid, Is.EqualTo("guid-intro"),
                "The dirty buffer keeps its original GUID identity.");
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(_fileStore.LastWrittenText, Is.Null, "The replacement asset must never be overwritten.");
        }

        [Test]
        public void ApplyProjectChange_CleanExternalEdit_ReparsesCommandsAndSemantics()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn",
                "NAR: first line");
            Assert.That(buffer.Commands, Has.Count.EqualTo(1));
            _fileStore.SetDiskText("guid-intro",
                "NAR: first line\n@set k='v'");

            _window.ApplyProjectChange();

            Assert.That(buffer.Text, Is.EqualTo("NAR: first line\n@set k='v'"));
            Assert.That(buffer.IsDirty, Is.False);
            Assert.That(buffer.Commands, Has.Count.EqualTo(2),
                "A clean external reload must reparse commands so cards describe the new revision.");
            Assert.That(buffer.Document.Text, Is.EqualTo(buffer.Text));
            Assert.That(buffer.WorkingValidation, Is.Not.Null,
                "Working-buffer semantics must be recomputed after an external reload.");
        }

        [Test]
        public void ApplyProjectChange_RenamedCleanAsset_ReparsesUnderNewScenarioId()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn",
                "@goto scenario:\"Renamed\"");
            Assert.That(buffer.WorkingValidation.BufferReferenceDiagnostics, Is.Not.Empty,
                "Before the rename this target is not the buffer's own scenario.");
            _fileStore.AddScenario("guid-intro", "Assets/Scenarios/Renamed.scn", "@goto scenario:\"Renamed\"");

            _window.ApplyProjectChange();

            Assert.That(buffer.ScenarioId, Is.EqualTo("Renamed"));
            Assert.That(buffer.WorkingValidation.BufferReferenceDiagnostics, Is.Empty,
                "Self-references must be recomputed under the renamed scenario ID.");
        }

        [Test]
        public void ProjectSearch_Prose_KeepsMatchingScenariosInTheTreeAndTracksWorkingEdits()
        {
            const string phrase = "amber lantern";
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Saved baseline");
            buffer.ApplyText("NAR: An amber lantern glows.");
            ScenarioProjectIndexEntry intro = BuildTextEntry("Intro", buffer.AssetPath, buffer.AssetGuid, buffer.SourceText);
            ScenarioProjectIndexEntry beta = BuildTextEntry("Beta", "Assets/Scenarios/Chapter/Beta.scn", "guid-beta",
                "NAR: Take the amber lantern.");
            ScenarioProjectIndexEntry camp = new ScenarioProjectIndexEntry
            {
                ScenarioId = "Camp", AssetPath = "Assets/SoScenarios/Camp.asset", SourceKind = ScenarioSourceKind.SoScenario,
            };
            camp.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Leave the amber lantern here." });
            ScenarioProjectIndexEntry unrelated = BuildTextEntry("Unrelated", "Assets/Scenarios/Unrelated.scn",
                "guid-unrelated", "NAR: Nothing to find.");
            _window.Index = BuildIndex(intro, beta, camp, unrelated);
            TreeView tree = _window.TreePane.Build();
            ScrollView results = _window.Search.BuildResultList();
            rootVisualElement.Add(tree);
            rootVisualElement.Add(results);
            _window.SearchQuery = phrase;

            _window.Search.Schedule();
            simulate.FrameUpdate();

            Assert.That(ReadListText(results), Does.Contain("Intro").And.Contain("Beta").And.Contain("Camp"));
            Assert.That(ReadListText(tree), Does.Contain("Intro").And.Contain("Beta").And.Contain("Camp")
                .And.Not.Contain("Unrelated").And.Not.Contain("[T]").And.Not.Contain("[A]"));
            Assert.That(((ScenarioTreeItem)tree.selectedItem).Entry, Is.SameAs(intro));

            buffer.ApplyText("NAR: The light is gone.");
            _window.Search.Rebuild();
            simulate.FrameUpdate();
            Assert.That(ReadListText(tree), Does.Not.Contain("Intro").And.Contain("Beta").And.Contain("Camp"));
            Assert.That(ReadListText(results), Does.Not.Contain("Intro"));

            _window.SearchQuery = "no such phrase";
            _window.Search.Schedule();
            simulate.FrameUpdate();
            Assert.That(ReadListText(tree), Does.Not.Contain("[T]").And.Not.Contain("[A]"));
            Assert.That(ReadListText(results), Does.Contain("No matches."));

            _window.SearchQuery = string.Empty;
            _window.Search.Schedule();
            simulate.FrameUpdate();
            Assert.That(ReadListText(tree), Does.Contain("Intro").And.Contain("Beta").And.Contain("Camp").And.Contain("Unrelated"));
            Assert.That(_window.TextBuffer, Is.SameAs(buffer));
            Assert.That(buffer.IsDirty, Is.True);
            Assert.That(_closePromptCount, Is.Zero, "Filtering must not navigate or discard working edits.");
        }

        [Test]
        public void ProjectSearch_OpeningResult_SelectsItsScenarioInTheFilteredTree()
        {
            ScenarioProjectIndexEntry camp = new ScenarioProjectIndexEntry
            {
                ScenarioId = "Camp", AssetPath = "Assets/SoScenarios/Camp.asset", SourceKind = ScenarioSourceKind.SoScenario,
            };
            camp.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "An amber lantern glows." });
            _window.Index = BuildIndex(camp);
            TreeView tree = _window.TreePane.Build();
            ScrollView results = _window.Search.BuildResultList();
            rootVisualElement.Add(tree);
            rootVisualElement.Add(results);
            _window.SearchQuery = "amber lantern";
            _window.Search.Schedule();
            simulate.FrameUpdate();

            simulate.Click(results.Q<Button>());
            simulate.FrameUpdate();

            Assert.That(((ScenarioTreeItem)tree.selectedItem).Entry, Is.SameAs(camp));
            Assert.That(_window.SelectedEntry, Is.SameAs(camp));
            Assert.That(_window.SelectedCommandIndex, Is.EqualTo(0));
            Assert.That(_window.SearchQuery, Is.EqualTo("amber lantern"));
        }

        [Test]
        public void ApplyProjectChange_UnchangedFile_RebuildsProjectSearch()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            _window.SearchQuery = "needle";
            _window.Search.BuildResultList();
            int refreshCount = 0;
            ScenarioProjectIndex stale = BuildIndex(BuildTextEntry("Intro", "Assets/Scenarios/Intro.scn",
                "guid-intro", "NAR: Hello"));
            ScenarioProjectIndex fresh = BuildIndex(
                BuildTextEntry("Intro", "Assets/Scenarios/Intro.scn", "guid-intro", "NAR: Hello"),
                BuildTextEntry("Beta", "Assets/Scenarios/Beta.scn", "guid-beta", "NAR: needle from Beta"));
            _window.IndexRefresh = () =>
            {
                refreshCount++;
                return refreshCount == 1 ? stale : fresh;
            };
            ScrollView searchList = _window.Search.ResultList;

            _window.ApplyProjectChange();
            Assert.That(ReadListText(searchList), Does.Not.Contain("Beta"));

            _window.ApplyProjectChange();

            Assert.That(ReadListText(searchList), Does.Contain("Beta"),
                "Search must observe content added in another scenario while this file is unchanged.");
            Assert.That(refreshCount, Is.EqualTo(2));
            Assert.That(_window.TextBuffer, Is.SameAs(buffer));
            Assert.That(buffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(buffer.IsDirty, Is.True, "Refreshing project data never disposes dirty text.");
            Assert.That(_closePromptCount, Is.EqualTo(0),
                "Project data that leaves the buffer untouched needs no close decision.");
        }

        [Test]
        public void ApplyProjectChange_UnchangedFile_PreservesBufferIdentityAgainstSameNamedAsset()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            // A replacement asset that reused the scenario ID must never capture this buffer.
            _window.IndexRefresh = () => BuildIndex(
                BuildTextEntry("Intro", "Assets/Scenarios/Other/Intro.scn", "guid-other", "NAR: replacement"),
                BuildTextEntry("Intro", "Assets/Scenarios/Intro.scn", "guid-intro", "NAR: Hello"));

            _window.ApplyProjectChange();

            ScenarioProjectIndexEntry selected = _window.SelectedEntry;
            Assert.That(selected.AssetGuid, Is.EqualTo("guid-intro"),
                "Selection follows the open buffer's GUID-resolved asset, not the scenario ID.");
            Assert.That(selected.AssetPath, Is.EqualTo("Assets/Scenarios/Intro.scn"));
            Assert.That(buffer.AssetGuid, Is.EqualTo("guid-intro"));
            Assert.That(buffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(_missingPromptCount, Is.EqualTo(0), "A same-named asset is not a missing asset.");
            Assert.That(_closePromptCount, Is.EqualTo(0));
        }

        [Test]
        public void ApplyProjectChange_UnchangedFile_RecomputesWorkingBufferSemantics()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn",
                "@goto scenario:\"Camp\"\nNAR: Hello");
            ScenarioProjectIndex withoutCamp = BuildIndex(BuildTextEntry("Intro", "Assets/Scenarios/Intro.scn",
                "guid-intro", "@goto scenario:\"Camp\"\nNAR: Hello"));
            ScenarioProjectIndex withCamp = BuildIndex(BuildTextEntry("Intro", "Assets/Scenarios/Intro.scn",
                "guid-intro", "@goto scenario:\"Camp\"\nNAR: Hello"));
            withCamp.ValidationInputs.KnownIds["Camp"] = ScenarioSourceKind.TextScenario;

            _window.IndexRefresh = () => withoutCamp;
            _window.ApplyProjectChange();
            Assert.That(HasWorkingDiagnosticAbout(buffer, "Camp"), Is.True,
                "The missing target is visible against the current project inputs.");

            _window.IndexRefresh = () => withCamp;
            _window.ApplyProjectChange();

            Assert.That(HasWorkingDiagnosticAbout(buffer, "Camp"), Is.False,
                "A target created elsewhere must clear the open buffer's stale missing-target error.");
        }
    }
}