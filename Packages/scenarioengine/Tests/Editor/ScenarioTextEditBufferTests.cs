using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

using NUnit.Framework;

using UnityEditor;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioTextEditBufferTests
    {
        private FakeFileStore _store;
        private ScenarioRecoveryStore _recovery;
        private string _recoveryRoot;
        private readonly List<Object> _created = new List<Object>();
        private ScenarioTextEditBuffer _buffer;

        [SetUp]
        public void SetUp()
        {
            _store = new FakeFileStore();
            _recoveryRoot = Path.Combine(Path.GetTempPath(), "ScenarioRecoveryTests",
                Guid.NewGuid().ToString("N"));
            _recovery = new ScenarioRecoveryStore(_recoveryRoot);
            _buffer = ScriptableObject.CreateInstance<ScenarioTextEditBuffer>();
            _created.Add(_buffer);
            _buffer.hideFlags = HideFlags.HideAndDontSave;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
            if (Directory.Exists(_recoveryRoot)) Directory.Delete(_recoveryRoot, true);
        }

        [Test]
        public void TrySave_Success_WritesResolvedPathAndClearsRecovery()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Saved");
            _buffer.PersistRecovery(_recovery, out _);
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null);

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.Saved));
            Assert.That(error, Is.Null);
            Assert.That(_buffer.IsDirty, Is.False);
            Assert.That(_store.LastWrittenPath, Is.EqualTo("Assets/Scenarios/Intro.scn"));
            Assert.That(_store.LastWrittenText, Is.EqualTo("NAR: Saved"));
            Assert.That(_store.ImportCount, Is.EqualTo(1));
            Assert.That(_recovery.Load("guid-1"), Is.Null);
        }

        [Test]
        public void TrySave_RenamedAsset_WritesToCurrentGuidPath()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Renamed.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Renamed");

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out _);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.Saved));
            Assert.That(_store.LastWrittenPath, Is.EqualTo("Assets/Scenarios/Renamed.scn"));
        }

        [Test]
        public void TrySave_RecreatedPathWithNewGuid_StillRequiresSaveAs()
        {
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Orphan");
            _store.AddScenario("guid-2", "Assets/Scenarios/Intro.scn", "NAR: Recreated");
            _store.RemoveScenario("guid-1");

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out _);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.MissingAsset));
            Assert.That(_store.LastWrittenPath, Is.Null);
        }

        [Test]
        public void TrySave_WriteFailure_KeepsDirtyBufferAndRecovery()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Broken");
            _store.WriteFailure = new IOException("disk full");

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.WriteFailed));
            Assert.That(error, Does.Contain("disk full"));
            Assert.That(_buffer.IsDirty, Is.True);
            Assert.That(_buffer.SourceText, Is.EqualTo("NAR: Hello"));
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null);
        }

        [Test]
        public void TrySave_ImportFailure_KeepsDirtyBufferAndRecovery()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Importless");
            _store.ImportFailure = new InvalidOperationException("import failed");

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.ImportFailed));
            Assert.That(error, Does.Contain("import failed"));
            Assert.That(_buffer.IsDirty, Is.True);
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null);
        }

        [Test]
        public void TrySave_HasErrors_RefusesAndPreservesEverything()
        {
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("@delay time:invalid");
            _buffer.Reparse();
            Assert.That(_buffer.HasErrors, Is.True);

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.HasErrors));
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(_buffer.IsDirty, Is.True);
            Assert.That(_store.LastWrittenPath, Is.Null);
        }

        [Test]
        public void TrySave_ExternalConflict_PreservesThreeVersionsAndBaseline()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: On Disk Now");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Baseline");
            _buffer.ApplyText("NAR: Local");

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out _);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.ExternalConflict));
            Assert.That(_buffer.SourceText, Is.EqualTo("NAR: Baseline"), "Baseline is not updated until a choice succeeds.");
            Assert.That(_buffer.Text, Is.EqualTo("NAR: Local"));
            Assert.That(_buffer.DiskText, Is.EqualTo("NAR: On Disk Now"));
            Assert.That(_buffer.HasExternalConflict, Is.True);
            Assert.That(_buffer.IsDirty, Is.True);
            Assert.That(_store.LastWrittenPath, Is.Null);
        }

        [Test]
        public void TrySave_OverwriteDiskAfterConflict_SucceedsAndClearsConflict()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: On Disk Now");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Baseline");
            _buffer.ApplyText("NAR: Local");
            _buffer.TrySave(_store, _recovery, overwriteDisk: false, out _);
            Assert.That(_buffer.HasExternalConflict, Is.True);

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: true, out _);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.Saved));
            Assert.That(_buffer.IsDirty, Is.False);
            Assert.That(_buffer.HasExternalConflict, Is.False);
            Assert.That(_buffer.SourceText, Is.EqualTo("NAR: Local"));
            Assert.That(_store.LastWrittenText, Is.EqualTo("NAR: Local"));
        }

        [Test]
        public void ReloadFrom_AfterConflict_TakesDiskVersionAndBecomesClean()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: On Disk Now");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Baseline");
            _buffer.ApplyText("NAR: Local");
            _buffer.TrySave(_store, _recovery, overwriteDisk: false, out _);

            _buffer.ReloadFrom(_buffer.DiskText);

            Assert.That(_buffer.Text, Is.EqualTo("NAR: On Disk Now"));
            Assert.That(_buffer.SourceText, Is.EqualTo("NAR: On Disk Now"));
            Assert.That(_buffer.IsDirty, Is.False);
            Assert.That(_buffer.HasExternalConflict, Is.False);
        }

        [Test]
        public void RestoreBaseline_DiscardsLocalEditsAndCanClearRecovery()
        {
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Baseline");
            _buffer.ApplyText("NAR: Local");
            _buffer.PersistRecovery(_recovery, out _);

            _buffer.RestoreBaseline();
            _buffer.ClearRecovery(_recovery, out _);

            Assert.That(_buffer.Text, Is.EqualTo("NAR: Baseline"));
            Assert.That(_buffer.IsDirty, Is.False);
            Assert.That(_recovery.Load("guid-1"), Is.Null);
        }

        [Test]
        public void TrySave_RecoveryWriteFailure_DoesNotHideWriteFailure()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            _store.WriteFailure = new IOException("disk full");
            FakeRecoveryStore failingRecovery = new FakeRecoveryStore(_recoveryRoot) { SaveFailure = new IOException("recovery disk full") };

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, failingRecovery, overwriteDisk: false,
                out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.WriteFailed));
            Assert.That(error, Does.Contain("Write").And.Contain("disk full"));
            Assert.That(error, Does.Contain("unsaved changes could not be backed up"));
            Assert.That(error.IndexOf("Write", StringComparison.Ordinal),
                Is.LessThan(error.IndexOf("unsaved changes could not be backed up", StringComparison.Ordinal)),
                "The original save failure must stay identifiable ahead of the recovery note.");
            Assert.That(_buffer.IsDirty, Is.True);
        }

        [Test]
        public void TrySave_ContentSavesButRecoveryDeleteFails_ReportsSavedWithRecoveryError()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            FakeRecoveryStore failingRecovery = new FakeRecoveryStore(_recoveryRoot) { RemoveFailure = new IOException("snapshot locked") };

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, failingRecovery, overwriteDisk: false,
                out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.SavedWithRecoveryError));
            Assert.That(_buffer.IsDirty, Is.False, "A successful content save still clears the dirty state.");
            Assert.That(_buffer.SourceText, Is.EqualTo("NAR: Changed"));
            Assert.That(error, Does.Contain("saved").And.Contain("recovery copy could not be removed"));
        }

        [Test]
        public void TrySaveAs_Success_RemovesOriginalSnapshotAndRekeysBuffer()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            _buffer.PersistRecovery(_recovery, out _);
            _store.NextImportGuid = "guid-2";

            ScenarioBufferSaveResult result = _buffer.TrySaveAs(_store, _recovery,
                "Assets/Scenarios/Other.scn", out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.Saved));
            Assert.That(error, Is.Null);
            Assert.That(_buffer.AssetGuid, Is.EqualTo("guid-2"));
            Assert.That(_buffer.AssetPath, Is.EqualTo("Assets/Scenarios/Other.scn"));
            Assert.That(_buffer.ScenarioId, Is.EqualTo("Other"), "Save As reparses under the destination ID.");
            Assert.That(_buffer.IsDirty, Is.False);
            Assert.That(_recovery.Load("guid-1"), Is.Null, "The original GUID snapshot must be removed.");
            Assert.That(_recovery.Load("guid-2"), Is.Null);
        }

        [Test]
        public void TrySaveAs_WriteFailure_PreservesOriginalSnapshotAndIdentity()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            _buffer.PersistRecovery(_recovery, out _);
            _store.WriteFailure = new IOException("disk full");

            ScenarioBufferSaveResult result = _buffer.TrySaveAs(_store, _recovery,
                "Assets/Scenarios/Other.scn", out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.WriteFailed));
            Assert.That(error, Does.Contain("Write").And.Contain("Other.scn"));
            Assert.That(_buffer.AssetGuid, Is.EqualTo("guid-1"), "Identity must not change on failure.");
            Assert.That(_buffer.ScenarioId, Is.EqualTo("Intro"));
            Assert.That(_buffer.IsDirty, Is.True);
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null, "The original snapshot must survive a failed Save As.");
        }

        [Test]
        public void TrySaveAs_ImportFailure_PreservesOriginalSnapshotAndIdentity()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            _buffer.PersistRecovery(_recovery, out _);
            _store.ImportFailure = new InvalidOperationException("import failed");

            ScenarioBufferSaveResult result = _buffer.TrySaveAs(_store, _recovery,
                "Assets/Scenarios/Other.scn", out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.ImportFailed));
            Assert.That(error, Does.Contain("Import").And.Contain("Other.scn"));
            Assert.That(_buffer.AssetGuid, Is.EqualTo("guid-1"));
            Assert.That(_buffer.IsDirty, Is.True);
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null);
        }

        [Test]
        public void TrySaveAs_MissingDestinationGuid_KeepsOriginalIdentityAndSnapshot()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            _buffer.PersistRecovery(_recovery, out _);
            _store.SkipGuidRegistration = true;

            ScenarioBufferSaveResult result = _buffer.TrySaveAs(_store, _recovery,
                "Assets/Scenarios/Other.scn", out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.ResolveFailed));
            Assert.That(error, Does.Contain("has not registered").And.Contain("as a scenario file"));
            Assert.That(_buffer.AssetGuid, Is.EqualTo("guid-1"));
            Assert.That(_buffer.ScenarioId, Is.EqualTo("Intro"));
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null);
        }

        [Test]
        public void CompareBaseline_ReflectsSavedFileAgainstStoredHash()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            ScenarioRecoverySnapshot snapshot = _buffer.CreateSnapshot();

            ScenarioRecoveryBaselineState state = ScenarioTextEditBuffer.CompareBaseline(snapshot, _store,
                out string savedText);

            Assert.That(state, Is.EqualTo(ScenarioRecoveryBaselineState.MatchesSaved));
            Assert.That(savedText, Is.EqualTo("NAR: Hello"));

            _store.SetDiskText("guid-1", "NAR: Edited externally");
            state = ScenarioTextEditBuffer.CompareBaseline(snapshot, _store, out savedText);
            Assert.That(state, Is.EqualTo(ScenarioRecoveryBaselineState.SavedChanged));
            Assert.That(savedText, Is.EqualTo("NAR: Edited externally"));

            _store.RemoveScenario("guid-1");
            state = ScenarioTextEditBuffer.CompareBaseline(snapshot, _store, out savedText);
            Assert.That(state, Is.EqualTo(ScenarioRecoveryBaselineState.SavedMissing));
            Assert.That(savedText, Is.Null);
        }

        [Test]
        public void PersistRecovery_DoesNotOverwriteUnresolvedSnapshot()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _recovery.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-1",
                CurrentText = "NAR: previous unsaved work",
                ScenarioId = "Intro",
            });
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: new edits");

            bool persisted = _buffer.PersistRecovery(_recovery, out string error);

            Assert.That(persisted, Is.True);
            Assert.That(error, Is.Null);
            ScenarioRecoverySnapshot snapshot = _recovery.Load("guid-1");
            Assert.That(snapshot.CurrentText, Is.EqualTo("NAR: previous unsaved work"),
                "An unresolved recovery snapshot must survive ordinary editing.");
        }

        [Test]
        public void PersistRecovery_AfterClaimingOwnership_UpdatesSnapshot()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _recovery.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-1",
                CurrentText = "NAR: previous unsaved work",
                ScenarioId = "Intro",
            });
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: restored work");
            _buffer.OwnsRecovery = true;

            bool persisted = _buffer.PersistRecovery(_recovery, out _);

            Assert.That(persisted, Is.True);
            ScenarioRecoverySnapshot snapshot = _recovery.Load("guid-1");
            Assert.That(snapshot.CurrentText, Is.EqualTo("NAR: restored work"),
                "After claiming ownership the buffer updates its own snapshot.");
        }

        [Test]
        public void TrySaveAs_PreservesUnresolvedOriginalSnapshot()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _recovery.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-1",
                CurrentText = "NAR: previous unsaved work",
                ScenarioId = "Intro",
            });
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Changed");
            _store.NextImportGuid = "guid-2";

            ScenarioBufferSaveResult result = _buffer.TrySaveAs(_store, _recovery,
                "Assets/Scenarios/Other.scn", out _);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.Saved));
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null,
                "An unresolved recovery snapshot survives Save As.");
        }

        [Test]
        public void TrySave_Success_PreservesUnresolvedSnapshot()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Hello");
            _recovery.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-1",
                CurrentText = "NAR: previous unsaved work",
                ScenarioId = "Intro",
            });
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Hello");
            _buffer.ApplyText("NAR: Saved");

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out _);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.Saved));
            Assert.That(_recovery.Load("guid-1"), Is.Not.Null,
                "An unresolved recovery snapshot survives a successful save of different work.");
        }

        [Test]
        public void TrySave_AfterScriptReload_ComparesTheFileWithTheTextLoadedBeforeTheReload()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Baseline");
            _buffer.ApplyText("NAR: Edited before the reload");
            ClearFieldsAScriptReloadClears(_buffer);

            ScenarioBufferSaveResult result = _buffer.TrySave(_store, _recovery, overwriteDisk: false, out string error);

            Assert.That(result, Is.EqualTo(ScenarioBufferSaveResult.Saved), error);
            Assert.That(_store.LastWrittenText, Is.EqualTo("NAR: Edited before the reload"));
        }

        [Test]
        public void PersistRecovery_AfterScriptReload_ReplacesTheCopyWrittenBeforeTheReload()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Baseline");
            _buffer.ApplyText("NAR: Edited before the reload");
            _buffer.PersistRecovery(_recovery, out _);
            ClearFieldsAScriptReloadClears(_buffer);

            _buffer.ApplyText("NAR: Edited after the reload");
            _buffer.PersistRecovery(_recovery, out _);

            Assert.That(_recovery.Load("guid-1").CurrentText, Is.EqualTo("NAR: Edited after the reload"));
        }

        [Test]
        public void UndoAfterSave_KeepsTheSavedTextAsTheBaseline()
        {
            _store.AddScenario("guid-1", "Assets/Scenarios/Intro.scn", "NAR: Baseline");
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Baseline");
            Undo.RegisterCompleteObjectUndo(_buffer, "Edit line");
            _buffer.ApplyText("NAR: Saved");
            _buffer.TrySave(_store, _recovery, overwriteDisk: false, out _);

            Undo.PerformUndo();

            Assert.That(_buffer.Text, Is.EqualTo("NAR: Baseline"));
            Assert.That(_buffer.SourceText, Is.EqualTo("NAR: Saved"));
            Assert.That(_buffer.IsTextDirty, Is.True);
            Undo.ClearUndo(_buffer);
        }

        private static void ClearFieldsAScriptReloadClears(ScenarioTextEditBuffer buffer)
        {
            FieldInfo[] fields = typeof(ScenarioTextEditBuffer).GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (FieldInfo field in fields)
            {
                if (field.IsNotSerialized) field.SetValue(buffer, null);
            }
        }

        private sealed class FakeRecoveryStore : ScenarioRecoveryStore
        {
            public Exception SaveFailure;
            public Exception RemoveFailure;

            public FakeRecoveryStore(string root) : base(root)
            {
            }

            public override void Save(ScenarioRecoverySnapshot snapshot)
            {
                if (SaveFailure != null) throw SaveFailure;
                base.Save(snapshot);
            }

            public override void Remove(string assetGuid)
            {
                if (RemoveFailure != null) throw RemoveFailure;
                base.Remove(assetGuid);
            }
        }

        private sealed class FakeFileStore : ScenarioTextFileStore
        {
            private readonly Dictionary<string, string> _pathsByGuid = new Dictionary<string, string>();
            private readonly Dictionary<string, string> _textByPath = new Dictionary<string, string>();
            private readonly HashSet<string> _existingPaths = new HashSet<string>();

            public Exception WriteFailure;
            public Exception ImportFailure;
            public bool SkipGuidRegistration;
            public string NextImportGuid;
            public int ImportCount;
            public string LastWrittenPath;
            public string LastWrittenText;

            public void AddScenario(string guid, string path, string text)
            {
                _pathsByGuid[guid] = path;
                _textByPath[path] = text;
                _existingPaths.Add(path);
            }

            public void RemoveScenario(string guid)
            {
                if (!_pathsByGuid.TryGetValue(guid, out string path)) return;
                _pathsByGuid.Remove(guid);
                _existingPaths.Remove(path);
                _textByPath.Remove(path);
            }

            public void SetDiskText(string guid, string text)
            {
                _textByPath[_pathsByGuid[guid]] = text;
            }

            public override string ResolvePath(string assetGuid)
            {
                return assetGuid != null && _pathsByGuid.TryGetValue(assetGuid, out string path) ? path : string.Empty;
            }

            public override string GetGuid(string assetPath)
            {
                foreach (KeyValuePair<string, string> pair in _pathsByGuid)
                {
                    if (string.Equals(pair.Value, assetPath, StringComparison.Ordinal)) return pair.Key;
                }

                return string.Empty;
            }

            public override bool FileExists(string path)
            {
                return !string.IsNullOrEmpty(path) && _existingPaths.Contains(path);
            }

            public override string ReadText(string path)
            {
                return _textByPath.TryGetValue(path, out string text) ? text : string.Empty;
            }

            public override void WriteTextAtomic(string path, string text)
            {
                if (WriteFailure != null) throw WriteFailure;
                LastWrittenPath = path;
                LastWrittenText = text;
                _textByPath[path] = text ?? string.Empty;
                _existingPaths.Add(path);
            }

            public override void ImportAsset(string assetPath)
            {
                if (ImportFailure != null) throw ImportFailure;
                ImportCount++;
                if (SkipGuidRegistration) return;
                if (GetGuid(assetPath).Length == 0)
                    _pathsByGuid[NextImportGuid ?? "guid-imported-" + ImportCount] = assetPath;
            }
        }
    }
}