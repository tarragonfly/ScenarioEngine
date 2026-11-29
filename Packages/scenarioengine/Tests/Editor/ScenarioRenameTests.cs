using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using UnityEditor;
using UnityEngine;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioRenameTests
    {
        private const string Root = "Assets/__ScenarioRenameTests";
        private const string DatabasePath = Root + "/Database/Database.asset";
        private string _settings;
        private string _targetGuid;
        private string _callerGuid;
        private Dictionary<string, byte[]> _originalFiles;
        private RenameFailureStore _store;

        [SetUp]
        public void SetUp()
        {
            Assert.That(File.Exists(ScenarioRename.RecoveryPath), Is.False, "Resolve real rename recovery before running these tests.");
            Assert.That(Directory.Exists(Root), Is.False);
            _settings = EditorJsonUtility.ToJson(ScenarioEngineSettings.instance);
            AssetDatabase.CreateFolder("Assets", "__ScenarioRenameTests");
            AssetDatabase.CreateFolder(Root, "Database");
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<ScenarioDatabase>(), DatabasePath);
            ScenarioEngineSettings.instance.ScenarioDatabasePath = DatabasePath;
            _store = new RenameFailureStore();
            _targetGuid = CreateText("Old", "# untouched\r\nNAR: Target\r\n");
            _callerGuid = CreateText("Caller", "// caller\r\n@nest scenario:Old\r\n@choice label:Leave target:Old\r\n");
            SoScenario asset = ScriptableObject.CreateInstance<SoScenario>();
            asset.ScenarioId = "AssetCaller";
            asset.Commands.Add(new CommandNestTextScenario { TargetTextScenarioId = "Old" });
            asset.Commands.Add(new CommandPlayTextScenario { ScenarioAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + "/Old.scn") });
            AssetDatabase.CreateAsset(asset, Root + "/AssetCaller.asset");
            AssetDatabase.SaveAssetIfDirty(asset);
            _originalFiles = Directory.GetFiles(Root, "*", SearchOption.AllDirectories)
                .ToDictionary(path => path.Replace('\\', '/'), File.ReadAllBytes);
        }

        [TearDown]
        public void TearDown()
        {
            ScenarioTextFileStore.Current = null;
            if (File.Exists(ScenarioRename.RecoveryPath))
                Assert.That(ScenarioRename.RestorePending(out string error), Is.True, error);
            if (_settings != null) EditorJsonUtility.FromJsonOverwrite(_settings, ScenarioEngineSettings.instance);
            AssetDatabase.DeleteAsset(Root);
            ScenarioProjectIndex.Invalidate();
        }

        private string CreateText(string id, string source)
        {
            string path = Root + "/" + id + ".scn";
            _store.WriteTextAtomic(path, source);
            _store.ImportAsset(path);
            string guid = AssetDatabase.AssetPathToGUID(path);
            return guid;
        }

        private static string ReadFirstId(string guid)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            return ScenarioTextIds.GetLocations(ScenarioTextParser.ParseDocument(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path)).Commands)[0].Id;
        }

        private ScenarioProjectIndex CreateIndex()
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            foreach (string filePath in Directory.GetFiles(Root, "*.scn").Concat(Directory.GetFiles(Root, "*.asset")))
            {
                string path = filePath.Replace('\\', '/');
                UnityEngine.Object asset = AssetDatabase.LoadMainAssetAtPath(path);
                string id = asset is SoScenario scenario ? scenario.ScenarioId : asset.name;
                ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
                {
                    Asset = asset, AssetPath = path, AssetGuid = AssetDatabase.AssetPathToGUID(path), ScenarioId = id,
                    SourceKind = asset is SoScenario ? ScenarioSourceKind.SoScenario : ScenarioSourceKind.TextScenario,
                    SourceText = asset is TextAsset text ? text.text : null
                };
                ScenarioTextAnalysis analysis = asset is SoScenario so
                    ? ScenarioSemanticAnalyzer.AnalyzeCommands(so.Commands)
                    : ScenarioSemanticAnalyzer.AnalyzeText(entry.SourceText, id, asset as TextAsset);
                entry.ReferenceUsages.AddRange(analysis.References);
                index.Entries.Add(entry);
            }
            return index;
        }

        [TestCase("New")]
        [TestCase("old")]
        public void Rename_ReloadsPersistedMixedReferencesAndKeepsGuidsAndLocalIds(string newId)
        {
            string lineId = ReadFirstId(_targetGuid);
            string choiceId = ReadFirstId(_callerGuid);
            using (ScenarioRename rename = ScenarioRename.Prepare(CreateIndex(), _targetGuid, "Old", newId, _store))
                Assert.That(rename.Apply(out string error), Is.True, error);
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            Assert.That(AssetDatabase.GUIDToAssetPath(_targetGuid), Is.EqualTo(Root + "/" + newId + ".scn"));
            Assert.That(File.ReadAllText(Root + "/" + newId + ".scn"), Is.EqualTo("# untouched\r\nNAR: Target\r\n"));
            Assert.That(File.ReadAllText(Root + "/Caller.scn"), Is.EqualTo($"// caller\r\n@nest scenario:\"{newId}\"\r\n@choice label:\"Leave\" target:\"{newId}\"\r\n"));
            Assert.That(((CommandNestTextScenario)AssetDatabase.LoadAssetAtPath<SoScenario>(Root + "/AssetCaller.asset").Commands[0]).TargetTextScenarioId, Is.EqualTo(newId));
            Assert.That(AssetDatabase.GetAssetPath(((CommandPlayTextScenario)AssetDatabase.LoadAssetAtPath<SoScenario>(Root + "/AssetCaller.asset").Commands[1]).ScenarioAsset),
                Is.EqualTo(Root + "/" + newId + ".scn"));
            Assert.That(ReadFirstId(_targetGuid), Is.EqualTo(lineId));
            Assert.That(ReadFirstId(_callerGuid), Is.EqualTo(choiceId));
            Assert.That(File.Exists(ScenarioRename.RecoveryPath), Is.False);
            AssertRecordedRename("Old", newId);
        }

        [TestCase("source")]
        [TestCase("asset")]
        [TestCase("move")]
        [TestCase("import")]
        public void Rename_LateFailureRestoresExactSavedFiles(string failure)
        {
            using ScenarioRename rename = ScenarioRename.Prepare(CreateIndex(), _targetGuid, "Old", "New", _store);
            _store.Failure = failure;
            Assert.That(rename.Apply(out string error), Is.False);
            Assert.That(error, Does.Contain("restored"));
            AssertOriginalFiles();
            Assert.That(File.Exists(ScenarioRename.RecoveryPath), Is.False);
        }

        [Test]
        public void Rename_AssetTargetSavesItsIdAndTextCallersWithoutChangingLocalIds()
        {
            string callerGuid = CreateText("AssetReference", "@choice label:Visit target:AssetCaller targettype:SoScenario");
            string choiceId = ReadFirstId(callerGuid);
            string assetGuid = AssetDatabase.AssetPathToGUID(Root + "/AssetCaller.asset");
            using ScenarioRename rename = ScenarioRename.Prepare(CreateIndex(), assetGuid, "AssetCaller", "AssetRenamed", _store);
            Assert.That(rename.Apply(out string error), Is.True, error);
            AssetDatabase.ImportAsset(Root + "/AssetRenamed.asset", ImportAssetOptions.ForceUpdate);
            Assert.That(AssetDatabase.GUIDToAssetPath(assetGuid), Is.EqualTo(Root + "/AssetRenamed.asset"));
            Assert.That(AssetDatabase.LoadAssetAtPath<SoScenario>(Root + "/AssetRenamed.asset").ScenarioId, Is.EqualTo("AssetRenamed"));
            Assert.That(File.ReadAllText(Root + "/AssetReference.scn"), Does.Contain("target:\"AssetRenamed\""));
            Assert.That(ReadFirstId(callerGuid), Is.EqualTo(choiceId));
            AssertRecordedRename("AssetCaller", "AssetRenamed");
        }

        [Test]
        public void Rename_RollbackFailurePersistsBlockingRecoveryAndCanRetryFromDisk()
        {
            using (ScenarioRename rename = ScenarioRename.Prepare(CreateIndex(), _targetGuid, "Old", "New", _store))
            {
                _store.Failure = "move";
                _store.FailRestore = true;
                Assert.That(rename.Apply(out string error), Is.False);
                Assert.That(error, Does.Contain("Recovery required"));
            }
            Assert.That(File.ReadAllText(ScenarioRename.RecoveryPath), Does.Contain("CompletedSteps").And.Contain("Bytes"));
            Assert.That(ScenarioProjectValidator.Validate().Diagnostics.Any(item => item.Code == "SCN-RENAME-RECOVERY"), Is.True);
            Assert.That(ScenarioDatabaseUpdater.UpdateDatabase(new ScenarioValidationResult()), Is.False);
            Assert.That(ScenarioRename.RestorePending(out string restoreError), Is.True, restoreError);
            AssertOriginalFiles();
        }

        [Test]
        public void Rename_RefusesToStartWithoutTheScenarioDatabase()
        {
            ScenarioEngineSettings.instance.ScenarioDatabasePath = Root + "/Database/Missing.asset";

            InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
                ScenarioRename.Prepare(CreateIndex(), _targetGuid, "Old", "New", _store));

            Assert.That(refused.Message, Does.Contain("database was not found"));
            AssertOriginalFiles();
        }

        [Test]
        public void Rename_RefusesADatabaseReplacedAfterPrepare()
        {
            string movedPath = Root + "/Database/Moved.asset";
            using ScenarioRename rename = ScenarioRename.Prepare(CreateIndex(), _targetGuid, "Old", "New", _store);
            Assert.That(AssetDatabase.MoveAsset(DatabasePath, movedPath), Is.Empty);
            Assert.That(AssetDatabase.CopyAsset(movedPath, DatabasePath), Is.True);

            Assert.That(rename.Apply(out string error), Is.False);

            Assert.That(error, Does.Contain("moved or was replaced"));
            Assert.That(AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(movedPath).RenamedScenarios, Is.Empty);
            Assert.That(AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(DatabasePath).RenamedScenarios, Is.Empty);
            Assert.That(AssetDatabase.GUIDToAssetPath(_targetGuid), Is.EqualTo(Root + "/Old.scn"));
        }

        [Test]
        public void BuildValidation_ReportsADatabaseWithoutIdentity()
        {
            using (SerializedObject database = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(DatabasePath)))
            {
                database.FindProperty("_databaseIdentity").stringValue = "ScenarioDatabase";
                database.ApplyModifiedPropertiesWithoutUndo();
            }

            ScenarioValidationResult result = ScenarioBuildValidator.ValidateProject(updateDatabase: false);

            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-DATABASE-IDENTITY"), Is.True);
        }

        [Test]
        public void Rename_RecoveryRefusesADatabaseMovedSinceTheInterruptedRename()
        {
            using (ScenarioRename rename = ScenarioRename.Prepare(CreateIndex(), _targetGuid, "Old", "New", _store))
            {
                _store.Failure = "move";
                _store.FailRestore = true;
                Assert.That(rename.Apply(out _), Is.False);
            }
            string movedPath = Root + "/Database/Moved.asset";
            Assert.That(AssetDatabase.MoveAsset(DatabasePath, movedPath), Is.Empty);

            Assert.That(ScenarioRename.RestorePending(out string movedError), Is.False);
            Assert.That(movedError, Does.Contain("moved from " + DatabasePath + " to " + movedPath));
            Assert.That(File.Exists(DatabasePath), Is.False);
            Assert.That(AssetDatabase.MoveAsset(movedPath, DatabasePath), Is.Empty);
            Assert.That(ScenarioRename.RestorePending(out string restoreError), Is.True, restoreError);
            AssertOriginalFiles();
        }

        [Test]
        public void Rename_RejectsStaleSourceAndCompetingBufferBeforeMutation()
        {
            ScenarioTextEditBuffer buffer = ScriptableObject.CreateInstance<ScenarioTextEditBuffer>();
            try
            {
                buffer.Load(_callerGuid, Root + "/Caller.scn", "Caller", File.ReadAllText(Root + "/Caller.scn"));
                buffer.ApplyText("NAR: Unsaved competing edit");
                Assert.Throws<InvalidOperationException>(() => ScenarioRename.Prepare(CreateIndex(), _targetGuid, "Old", "New", _store));
                AssertOriginalFiles();
            }
            finally { UnityEngine.Object.DestroyImmediate(buffer); }
            ScenarioProjectIndex stale = CreateIndex();
            File.AppendAllText(Root + "/Caller.scn", "# external edit");
            AssetDatabase.ImportAsset(Root + "/Caller.scn", ImportAssetOptions.ForceUpdate);
            Assert.Throws<InvalidOperationException>(() => ScenarioRename.Prepare(stale, _targetGuid, "Old", "New", _store));
            Assert.That(File.ReadAllText(Root + "/Caller.scn"), Does.EndWith("# external edit"));
            Assert.That(File.Exists(ScenarioRename.RecoveryPath), Is.False);
        }

        private static void AssertRecordedRename(string oldId, string newId)
        {
            AssetDatabase.ImportAsset(DatabasePath, ImportAssetOptions.ForceUpdate);
            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(DatabasePath);
            Assert.That(database.RenamedScenarios.Select(rename => (rename.OldId, rename.NewId)), Is.EqualTo(new[] { (oldId, newId) }));
        }

        private void AssertOriginalFiles()
        {
            Assert.That(AssetDatabase.GUIDToAssetPath(_targetGuid), Is.EqualTo(Root + "/Old.scn"));
            foreach (KeyValuePair<string, byte[]> file in _originalFiles)
                Assert.That(File.ReadAllBytes(file.Key), Is.EqualTo(file.Value), file.Key);
        }

        private sealed class RenameFailureStore : ScenarioTextFileStore
        {
            public string Failure;
            public bool FailRestore;

            public override void WriteTextAtomic(string path, string text)
            {
                if (Failure == "source" && path.EndsWith("Caller.scn", StringComparison.Ordinal))
                {
                    Failure = null;
                    throw new IOException("Injected write failure");
                }
                base.WriteTextAtomic(path, text);
            }

            public override void WriteBytesAtomic(string path, byte[] bytes)
            {
                if (FailRestore && Failure == null) throw new IOException("Injected rollback failure");
                base.WriteBytesAtomic(path, bytes);
            }

            public override void SaveAsset(UnityEngine.Object asset)
            {
                base.SaveAsset(asset);
                if (Failure != "asset") return;
                Failure = null;
                throw new IOException("Injected asset save failure");
            }

            public override void ImportAsset(string assetPath)
            {
                base.ImportAsset(assetPath);
                if (Failure != "import") return;
                Failure = null;
                throw new IOException("Injected import failure");
            }

            public override void MoveAsset(string oldPath, string newPath)
            {
                base.MoveAsset(oldPath, newPath);
                if (Failure != "move") return;
                Failure = null;
                throw new IOException("Injected move failure");
            }
        }
    }
}