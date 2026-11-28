using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.TestFramework;
using UnityEngine.TestTools;

namespace ScenarioEngine.Editor.Tests
{
    /// <summary>Close, save, Save As and conflict decisions that must never lose an unsaved scenario.</summary>
    public sealed class ScenarioEditorSaveDecisionTests : ScenarioEditorWindowTestBase
    {
        [Test]
        public void TryCloseTextBuffer_Cancel_LeavesStateUnchanged()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();

            bool allowed = _window.TryCloseTextBuffer();

            Assert.That(allowed, Is.False);
            Assert.That(_closePromptCount, Is.EqualTo(1));
            Assert.That(_window.TextBuffer, Is.SameAs(buffer));
            Assert.That(buffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(buffer.IsDirty, Is.True);
        }

        [Test]
        public void TryCloseTextBuffer_Discard_DisposesOnlyThroughTheDecision()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello")
                .ApplyText("NAR: Unsaved work");
            _window.PersistRecoverySnapshot(force: true);
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null);
            _window.ClosePrompt = () =>
            {
                _closePromptCount++;
                return ScenarioBufferCloseChoice.Discard;
            };

            bool allowed = _window.TryCloseTextBuffer();

            Assert.That(allowed, Is.True);
            Assert.That(_closePromptCount, Is.EqualTo(1));
            Assert.That(_window.TextBuffer, Is.Null);
            Assert.That(_recovery.Load("guid-intro"), Is.Null, "Explicit discard removes the recovery snapshot.");
        }

        [Test]
        public void TryCloseTextBuffer_SaveFailure_KeepsDirtyBufferAndAborts()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello")
                .ApplyText("NAR: Unsaved work");
            _window.ClosePrompt = () =>
            {
                _closePromptCount++;
                return ScenarioBufferCloseChoice.Save;
            };
            _fileStore.WriteFailure = new IOException("locked");
            LogAssert.Expect(LogType.Error, "[ScenarioEditorWindow] Save failed: Write 'Assets/Scenarios/Intro.scn' failed: locked");

            bool allowed = _window.TryCloseTextBuffer();

            Assert.That(allowed, Is.False, "A failed save aborts the requested action.");
            Assert.That(_window.TextBuffer, Is.Not.Null);
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null, "A failed save preserves the recovery snapshot.");
        }

        [Test]
        public void TryCloseTextBuffer_SaveSuccess_LeavesBufferClean()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello")
                .ApplyText("NAR: Saved work");
            _window.ClosePrompt = () =>
            {
                _closePromptCount++;
                return ScenarioBufferCloseChoice.Save;
            };

            bool allowed = _window.TryCloseTextBuffer();

            Assert.That(allowed, Is.True);
            Assert.That(_window.TextBuffer, Is.Not.Null);
            Assert.That(_window.TextBuffer.IsDirty, Is.False);
            Assert.That(_fileStore.LastWrittenText, Is.EqualTo("NAR: Saved work"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ToolbarSave_WithoutSourceWindow_SavesDraftOrPreservesCancelledConflict(bool externalChange)
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _window.BuildCommandToolbar(rootVisualElement);
            ToolbarButton saveButton = rootVisualElement.Q<ToolbarButton>("saveScenario");
            Assert.That(saveButton, Is.Not.Null);
            Assert.That(saveButton.enabledSelf, Is.False);
            buffer.ApplyText("NAR: Saved from a command card");
            _window.UpdateUnsavedState();
            Assert.That(saveButton.enabledSelf, Is.True);
            if (externalChange) _fileStore.SetDiskText("guid-intro", "NAR: External edit");

            simulate.FrameUpdate();
            simulate.Click(saveButton);
            simulate.FrameUpdate();

            Assert.That(_window.TextEditorWindow, Is.Null);
            Assert.That(buffer.IsDirty, Is.EqualTo(externalChange));
            Assert.That(saveButton.enabledSelf, Is.EqualTo(externalChange));
            Assert.That(_conflictPromptCount, Is.EqualTo(externalChange ? 1 : 0));
            Assert.That(_fileStore.LastWrittenText,
                Is.EqualTo(externalChange ? null : "NAR: Saved from a command card"));
            Assert.That(buffer.Text, Is.EqualTo("NAR: Saved from a command card"));
        }

        [Test]
        public void ToolbarSave_WritesDirtyAssetScenarioAndDisablesTheButton()
        {
            const string root = "Assets/__ScenarioToolbarSaveTests";
            Assert.That(Directory.Exists(root), Is.False);
            AssetDatabase.CreateFolder("Assets", "__ScenarioToolbarSaveTests");
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            string path = root + "/ToolbarSave.asset";
            try
            {
                scenario.ScenarioId = "ToolbarSave";
                AssetDatabase.CreateAsset(scenario, path);
                string savedText = File.ReadAllText(path);
                ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
                {
                    ScenarioId = scenario.ScenarioId, AssetPath = path,
                    SourceKind = ScenarioSourceKind.SoScenario, Asset = scenario,
                };
                _window.SetSelectedEntry(entry);
                _window.IndexRefresh = () =>
                {
                    ScenarioProjectIndex index = new ScenarioProjectIndex();
                    index.Entries.Add(entry);
                    return index;
                };
                _window.BuildCommandToolbar(rootVisualElement);
                ToolbarButton saveButton = rootVisualElement.Q<ToolbarButton>("saveScenario");
                Assert.That(saveButton.enabledSelf, Is.False);
                scenario.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Saved asset edit" });
                _window.HandleInlineCommandChanged(0);
                Assert.That(saveButton.enabledSelf, Is.True);

                simulate.FrameUpdate();
                simulate.Click(saveButton);
                simulate.FrameUpdate();

                Assert.That(EditorUtility.IsDirty(scenario), Is.False);
                Assert.That(saveButton.enabledSelf, Is.False);
                Assert.That(File.ReadAllText(path), Is.Not.EqualTo(savedText));
                Assert.That(_window.TextEditorWindow, Is.Null);
            }
            finally
            {
                _window.StepInspector.CloseSerializedScenario();
                AssetDatabase.DeleteAsset(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TreeSelection_CancelledNavigation_RestoresEditedScenarioHighlightOrClearsFilteredSelection(bool filterOutEditedScenario)
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            ScenarioProjectIndex index = BuildIndex(
                BuildTextEntry("Intro", buffer.AssetPath, buffer.AssetGuid, buffer.SourceText),
                BuildTextEntry("Other", "Assets/Scenarios/Other.scn", "guid-other", "NAR: Other"));
            _window.Index = index;
            _window.SearchQuery = filterOutEditedScenario ? "Other" : string.Empty;
            TreeView tree = _window.TreePane.Build();
            rootVisualElement.Add(tree);
            _window.Search.Rebuild(rebuildUnfilteredTree: true);
            List<TreeViewItemData<ScenarioTreeItem>> roots = ScenarioTree.Build(index.Entries);
            Assert.That(ScenarioTreePane.TryFindItem(roots, "Other", out ScenarioTreeItem other), Is.True);
            int backCount = _window.NavigationHistory.BackCount;

            for (int attempt = 0; attempt < 2; attempt++)
            {
                tree.SetSelectionById(other.Id);

                Assert.That(_closePromptCount, Is.EqualTo(attempt + 1), "Restoring the highlight must not reopen the prompt.");
                ScenarioTreeItem selected = tree.selectedItem as ScenarioTreeItem;
                Assert.That(selected?.Entry?.ScenarioId, Is.EqualTo(filterOutEditedScenario ? null : "Intro"));
                Assert.That(_window.TreePane.SelectedItem, Is.SameAs(selected));
            }

            Assert.That(_window.NavigationHistory.BackCount, Is.EqualTo(backCount));
            Assert.That(_window.SelectedScenarioId, Is.EqualTo("Intro"));
            Assert.That(_window.TextBuffer, Is.SameAs(buffer));
            Assert.That(buffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
        }

        [Test]
        public void GoBack_CancelledByDirtyPrompt_LeavesHistoryAndSelectionUnchanged()
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            TextAsset introAsset = new TextAsset("NAR: Hello");
            _created.Add(introAsset);
            index.Entries.Add(new ScenarioProjectIndexEntry
            {
                ScenarioId = "Intro",
                AssetPath = "Assets/Scenarios/Intro.scn",
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = introAsset,
                SourceText = "NAR: Hello",
            });
            TextAsset otherAsset = new TextAsset("NAR: Other");
            _created.Add(otherAsset);
            index.Entries.Add(new ScenarioProjectIndexEntry
            {
                ScenarioId = "Other",
                AssetPath = "Assets/Scenarios/Other.scn",
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = otherAsset,
                SourceText = "NAR: Other",
            });
            _window.Index = index;
            _fileStore.AddScenario("guid-intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _fileStore.AddScenario("guid-other", "Assets/Scenarios/Other.scn", "NAR: Other");
            ScenarioNavigationLocation toOther = new ScenarioNavigationLocation("Other", 0,
                assetPath: "Assets/Scenarios/Other.scn");
            ScenarioNavigationLocation toIntro = new ScenarioNavigationLocation("Intro", 1,
                assetPath: "Assets/Scenarios/Intro.scn");
            Assert.That(_window.GoToLocation(toOther), Is.True, "History needs two successful visits first.");
            Assert.That(_window.GoToLocation(toIntro), Is.True);
            ScenarioTextEditBuffer current = _window.TextBuffer;
            current.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            int backCountBefore = _window.NavigationHistory.BackCount;

            _window.GoBack();

            Assert.That(_closePromptCount, Is.EqualTo(1));
            Assert.That(_window.NavigationHistory.BackCount, Is.EqualTo(backCountBefore),
                "A cancelled Back must not commit history.");
            Assert.That(_window.SelectedScenarioId, Is.EqualTo("Intro"));
            Assert.That(_window.TextBuffer, Is.SameAs(current));
        }

        [Test]
        public void SaveChanges_FailedSave_KeepsUnsavedChangesFlagAndBuffer()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _window.TextBuffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            _window.ClosePrompt = () =>
            {
                _closePromptCount++;
                return ScenarioBufferCloseChoice.Save;
            };
            _fileStore.WriteFailure = new IOException("locked");
            LogAssert.Expect(LogType.Error,
                "[ScenarioEditorWindow] Save failed: Write 'Assets/Scenarios/Intro.scn' failed: locked");

            _window.SaveChanges();

            Assert.That(_window.hasUnsavedChanges, Is.True,
                "Unity cancels closing when this flag stays set after SaveChanges.");
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
        }

        [Test]
        public void PlayModeEntry_Cancel_KeepsDirtyBuffer()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();

            _window.HandlePlayModeStateChanged(PlayModeStateChange.ExitingEditMode);

            Assert.That(_closePromptCount, Is.EqualTo(1),
                "Entering Play Mode passes through the close decision while the buffer is dirty.");
            Assert.That(_window.TextBuffer, Is.SameAs(buffer));
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
        }

        [Test]
        public void ResolveConflictChoice_OverwriteWithRecoveryCleanupFailure_IsASuccessfulSave()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            _fileStore.SetDiskText("guid-intro", "NAR: External change");
            buffer.SetExternalConflict("NAR: External change");
            FailingRemoveRecoveryStore recovery = new FailingRemoveRecoveryStore(_recoveryRoot);
            recovery.RemoveFailure = new IOException("snapshot locked");
            _window.RecoveryStore = recovery;
            buffer.PersistRecovery(recovery, out _);
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null);
            LogAssert.Expect(LogType.Warning,
                "[ScenarioEditorWindow] The scenario was saved, but its old recovery copy " +
                "could not be removed: snapshot locked");

            bool resolved = _window.ResolveConflictChoice(ScenarioBufferConflictChoice.OverwriteDisk);

            Assert.That(resolved, Is.True,
                "Written content is a successful overwrite even when snapshot cleanup fails.");
            Assert.That(_fileStore.LastWrittenText, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(buffer.IsDirty, Is.False);
            Assert.That(buffer.HasExternalConflict, Is.False);
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null,
                "The leftover snapshot stays available and is never reported as a failed save.");
        }

        [Test]
        public void ResolveConflictChoice_OverwriteWriteFailure_KeepsDirtyTextAndConflict()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            _window.UpdateUnsavedState();
            _fileStore.SetDiskText("guid-intro", "NAR: External change");
            buffer.SetExternalConflict("NAR: External change");
            _fileStore.WriteFailure = new IOException("locked");
            LogAssert.Expect(LogType.Error,
                "[ScenarioEditorWindow] Overwrite failed: Write 'Assets/Scenarios/Intro.scn' failed: locked");

            bool resolved = _window.ResolveConflictChoice(ScenarioBufferConflictChoice.OverwriteDisk);

            Assert.That(resolved, Is.False, "A genuine write failure still aborts the overwrite.");
            Assert.That(buffer.IsDirty, Is.True);
            Assert.That(buffer.Text, Is.EqualTo("NAR: Unsaved work"));
            Assert.That(buffer.HasExternalConflict, Is.True);
        }

        [Test]
        public void SourceWindow_SaveChanges_Success_ClearsTheCloseDecision()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello")
                .ApplyText("NAR: Saved work");
            EditorWindow sourceWindow = CreateSourceWindow();
            _window.UpdateUnsavedState();
            sourceWindow.SaveChanges();

            Assert.That(_fileStore.LastWrittenText, Is.EqualTo("NAR: Saved work"));
            Assert.That(_window.TextBuffer.IsDirty, Is.False);
            Assert.That(sourceWindow.hasUnsavedChanges, Is.False,
                "A successful save lets Unity close the source window.");
            Assert.That(_window.hasUnsavedChanges, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SourceWindow_SaveChanges_WriteOrImportFailure_KeepsTheCloseDecision(bool failImport)
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello")
                .ApplyText("NAR: Unsaved work");
            EditorWindow sourceWindow = CreateSourceWindow();
            _window.UpdateUnsavedState();
            if (failImport) _fileStore.ImportFailure = new IOException("locked");
            else _fileStore.WriteFailure = new IOException("locked");
            LogAssert.Expect(LogType.Error,
                $"[ScenarioEditorWindow] Save failed: {(failImport ? "Import" : "Write")} 'Assets/Scenarios/Intro.scn' failed: locked");
            sourceWindow.SaveChanges();

            Assert.That(sourceWindow.hasUnsavedChanges, Is.True,
                "Unity cancels closing when this flag stays set after SaveChanges.");
            Assert.That(_window.hasUnsavedChanges, Is.True);
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: Unsaved work"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SourceWindow_SaveRewrittenText_CompletesWithoutIdentityReview(bool useSaveButton)
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Original line");
            buffer.ApplyText("NAR: Current edit");
            buffer.Reparse();
            Assert.That(buffer.HasResolvedIds, Is.True);
            EditorWindow sourceWindow = CreateSourceWindow();
            Button saveButton = sourceWindow.rootVisualElement.Query<Button>().ToList().Find(button => button.text == "Save Changes");
            _window.UpdateUnsavedState();
            if (useSaveButton)
            {
                rootVisualElement.Add(saveButton);
                simulate.FrameUpdate();
                simulate.Click(saveButton);
                simulate.FrameUpdate();
            }
            else sourceWindow.SaveChanges();

            Assert.That(_fileStore.LastWrittenText, Is.EqualTo("NAR: Current edit"));
            Assert.That(buffer.IsTextDirty, Is.False);
            Assert.That(sourceWindow.hasUnsavedChanges, Is.False, "Saved prose must not trap the source window open.");
            Assert.That(saveButton.enabledSelf, Is.False);
            Assert.That(_window.hasUnsavedChanges, Is.False);
            Assert.That(_recovery.Load(buffer.AssetGuid), Is.Null);
            Assert.That(_window.BuildStateBadges(), Does.Contain("All changes saved").And.Not.Contain("Unsaved"));
            Assert.That(sourceWindow.rootVisualElement.Q<Button>("reviewSourceIds"), Is.Null);
        }

        [Test]
        public void SourceWindow_DiscardChanges_RevertsTextAndRemovesRecovery()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            buffer.ApplyText("NAR: Unsaved work");
            EditorWindow sourceWindow = CreateSourceWindow();
            _window.UpdateUnsavedState();
            _window.PersistRecoverySnapshot(force: true);
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null);
            sourceWindow.DiscardChanges();

            Assert.That(_window.TextBuffer, Is.SameAs(buffer),
                "Discarding text keeps the parent workspace open on the saved content.");
            Assert.That(buffer.Text, Is.EqualTo("NAR: Hello"));
            Assert.That(buffer.IsDirty, Is.False);
            Assert.That(sourceWindow.hasUnsavedChanges, Is.False);
            Assert.That(_recovery.Load("guid-intro"), Is.Null,
                "An explicit discard removes the recovery snapshot.");
        }
    }
}