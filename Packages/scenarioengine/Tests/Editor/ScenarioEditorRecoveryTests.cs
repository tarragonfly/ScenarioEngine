using NUnit.Framework;

using UnityEngine;

namespace ScenarioEngine.Editor.Tests
{
    /// <summary>Recovery copies of unsaved work and restoring them after a crash, reload or rename.</summary>
    public sealed class ScenarioEditorRecoveryTests : ScenarioEditorWindowTestBase
    {
        [Test]
        public void RecoverySnapshot_SurvivesBufferLossLikeAnAssemblyReload()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            buffer.ApplyText("NAR: crash copy");
            _window.HandleBeforeAssemblyReload();
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null);

            _window.DisposeTextBuffer();
            ScenarioRecoverySnapshot snapshot = _recovery.Load("guid-intro");

            Assert.That(snapshot.CurrentText, Is.EqualTo("NAR: crash copy"));
        }

        [Test]
        public void RestoreRecovery_ReappliesSnapshotAsUnsavedWork()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            ScenarioRecoverySnapshot snapshot = new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-intro",
                LastPath = "Assets/Scenarios/Intro.scn",
                BaselineHash = ScenarioContentHash.Calculate("NAR: Baseline"),
                CurrentText = "NAR: restored work",
                ScenarioId = "Intro",
            };
            _recovery.Save(snapshot);

            _window.RestoreRecovery(snapshot);

            Assert.That(_window.TextBuffer, Is.Not.Null);
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: restored work"));
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null, "Restore keeps the snapshot until Save or Discard.");
        }

        [Test]
        public void RestoreRecovery_DirtyBuffer_RequiresCloseDecisionFirst()
        {
            ScenarioTextEditBuffer buffer = CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            buffer.ApplyText("NAR: newer unsaved work");
            _window.UpdateUnsavedState();
            ScenarioRecoverySnapshot snapshot = new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-intro",
                LastPath = "Assets/Scenarios/Intro.scn",
                CurrentText = "NAR: older recovery",
                ScenarioId = "Intro",
            };
            _recovery.Save(snapshot);

            _window.RestoreRecovery(snapshot);

            Assert.That(_closePromptCount, Is.EqualTo(1), "Restore must pass through Save, Discard, or Cancel.");
            Assert.That(_window.TextBuffer, Is.SameAs(buffer));
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: newer unsaved work"));
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null);
        }

        [Test]
        public void RestoreRecovery_ResolvesIdentityByGuid_AfterRename()
        {
            TextAsset renamedAsset = new TextAsset("NAR: Renamed saved");
            _created.Add(renamedAsset);
            ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
            {
                ScenarioId = "Renamed",
                AssetPath = "Assets/Scenarios/Renamed.scn",
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = renamedAsset,
                SourceText = "NAR: Renamed saved",
            };
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(entry);
            _window.Index = index;
            _window.SetScenarioSelection("Other", -1);
            _fileStore.AddScenario("guid-1", "Assets/Scenarios/Renamed.scn", "NAR: Renamed saved");
            ScenarioRecoverySnapshot snapshot = new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-1",
                LastPath = "Assets/Scenarios/Intro.scn",
                CurrentText = "NAR: recovered under old name",
                ScenarioId = "Intro",
            };
            _recovery.Save(snapshot);

            _window.RestoreRecovery(snapshot);

            Assert.That(_window.SelectedScenarioId, Is.EqualTo("Renamed"));
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: recovered under old name"));
            Assert.That(_window.TextBuffer.AssetGuid, Is.EqualTo("guid-1"));
        }

        [Test]
        public void RestoreRecovery_MissingGuid_NeverOverwritesAReusedScenarioId()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: replacement asset");
            _fileStore.RemoveScenario("guid-intro");
            _fileStore.AddScenario("guid-new", "Assets/Scenarios/Intro.scn", "NAR: replacement asset");
            ScenarioRecoverySnapshot snapshot = new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-old",
                LastPath = "Assets/Scenarios/Intro.scn",
                CurrentText = "NAR: orphaned recovery",
                ScenarioId = "Intro",
            };
            _recovery.Save(snapshot);

            _window.RestoreRecovery(snapshot);

            Assert.That(_missingPromptCount, Is.EqualTo(1), "A gone GUID runs the Save As / Discard / Cancel decision.");
            Assert.That(_fileStore.LastWrittenPath, Is.Null, "The reused Intro asset must never be overwritten.");
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: orphaned recovery"));
            Assert.That(_window.TextBuffer.IsDirty, Is.True);
            Assert.That(_recovery.Load("guid-old"), Is.Not.Null);
        }

        [Test]
        public void RestoreRecovery_BaselineChanged_PromptsAndPreservesSnapshotOnCancel()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: original baseline");
            ScenarioTextEditBuffer buffer = _window.TextBuffer;
            buffer.ApplyText("NAR: recovered work");
            ScenarioRecoverySnapshot snapshot = buffer.CreateSnapshot();
            _recovery.Save(snapshot);
            _fileStore.SetDiskText("guid-intro", "NAR: saved file changed since the snapshot");
            buffer.MarkSaved("NAR: saved file changed since the snapshot");
            int divergencePrompts = 0;
            _window.RecoveryDivergencePrompt = () =>
            {
                divergencePrompts++;
                return ScenarioRecoveryDivergenceChoice.Cancel;
            };

            _window.RestoreRecovery(snapshot);

            Assert.That(divergencePrompts, Is.EqualTo(1),
                "A changed saved file must be shown as a recovery-versus-disk conflict.");
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null,
                "Cancel preserves the original snapshot until a choice succeeds.");
        }

        [Test]
        public void RestoreRecovery_BaselineChanged_DiscardRecoveryRemovesSnapshot()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: original baseline");
            ScenarioTextEditBuffer buffer = _window.TextBuffer;
            buffer.ApplyText("NAR: recovered work");
            ScenarioRecoverySnapshot snapshot = buffer.CreateSnapshot();
            _recovery.Save(snapshot);
            _fileStore.SetDiskText("guid-intro", "NAR: saved file changed since the snapshot");
            buffer.MarkSaved("NAR: saved file changed since the snapshot");
            _window.RecoveryDivergencePrompt = () => ScenarioRecoveryDivergenceChoice.DiscardRecovery;

            _window.RestoreRecovery(snapshot);

            Assert.That(_recovery.Load("guid-intro"), Is.Null);
        }

        [Test]
        public void EditAfterRecoveryOffered_DoesNotOverwriteRecovery()
        {
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            _window.TextBuffer.ApplyText("NAR: crash copy");
            _window.HandleBeforeAssemblyReload();
            Assert.That(_recovery.Load("guid-intro"), Is.Not.Null);
            _window.DisposeTextBuffer();
            CreateTextBuffer("Intro", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            _window.TextBuffer.ApplyText("NAR: new edits after reload");

            _window.PersistRecoverySnapshot(force: true);

            ScenarioRecoverySnapshot snapshot = _recovery.Load("guid-intro");
            Assert.That(snapshot, Is.Not.Null);
            Assert.That(snapshot.CurrentText, Is.EqualTo("NAR: crash copy"),
                "Ordinary editing must not overwrite an unresolved recovery snapshot.");
        }

        [Test]
        public void RestoreRecovery_GuidResolvesButNoIndexEntry_KeepsSnapshotUnattached()
        {
            TextAsset replacementAsset = new TextAsset("NAR: replacement asset");
            _created.Add(replacementAsset);
            ScenarioProjectIndexEntry replacementEntry = new ScenarioProjectIndexEntry
            {
                ScenarioId = "Intro",
                AssetPath = "Assets/Scenarios/Intro.scn",
                SourceKind = ScenarioSourceKind.TextScenario,
                Asset = replacementAsset,
                SourceText = "NAR: replacement asset",
            };
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(replacementEntry);
            _window.Index = index;
            _fileStore.AddScenario("guid-new", "Assets/Scenarios/Intro.scn", "NAR: replacement asset");
            _fileStore.AddScenario("guid-old", "Assets/Scenarios/OtherName.scn", "NAR: saved copy");
            _window.SetSelectedEntry(replacementEntry);
            _window.CreateTextBuffer();
            ScenarioTextEditBuffer replacementBuffer = _window.TextBuffer;
            ScenarioRecoverySnapshot snapshot = new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-old",
                LastPath = "Assets/Scenarios/OtherName.scn",
                CurrentText = "NAR: recovered work",
                ScenarioId = "Intro",
            };
            _recovery.Save(snapshot);

            _window.RestoreRecovery(snapshot);

            Assert.That(_window.TextBuffer, Is.SameAs(replacementBuffer),
                "A snapshot must never attach to a same-named replacement asset.");
            Assert.That(_window.TextBuffer.Text, Is.EqualTo("NAR: replacement asset"));
            Assert.That(_recovery.Load("guid-old"), Is.Not.Null,
                "The snapshot stays available until its exact asset can be opened.");
        }
    }
}