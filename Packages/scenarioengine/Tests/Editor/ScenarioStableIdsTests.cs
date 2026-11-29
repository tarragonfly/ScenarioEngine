using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioStableIdsTests
    {
        private const string Root = "Assets/__ScenarioStableIdsTests";
        private readonly List<Object> _created = new List<Object>();
        private ScenarioTextEditBuffer _buffer;
        private ScenarioRecoveryStore _recovery;
        private FailingSourceStore _store;
        private string _guid;

        [SetUp]
        public void SetUp()
        {
            Assert.That(Directory.Exists(Root), Is.False);
            AssetDatabase.CreateFolder("Assets", "__ScenarioStableIdsTests");
            _store = new FailingSourceStore();
            ScenarioTextFileStore.Current = _store;
            string source = "@dialogue id:first speaker:NAR text:One\n@dialogue id:second speaker:NAR text:One\n@choice id:leave label:Leave target:End";
            string path = Root + "/Test.scn";
            _store.WriteTextAtomic(path, source);
            _store.ImportAsset(path);
            _guid = AssetDatabase.AssetPathToGUID(path);
            _buffer = ScriptableObject.CreateInstance<ScenarioTextEditBuffer>();
            _created.Add(_buffer);
            _buffer.Load(_guid, path, "Test", source);
            _buffer.Reparse();
            _recovery = new ScenarioRecoveryStore("Temp/ScenarioStableIdRecoveryTests");
        }

        [TearDown]
        public void TearDown()
        {
            if (_buffer != null)
            {
                Undo.ClearUndo(_buffer);
            }

            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
            _recovery?.Remove(_guid);
            ScenarioTextFileStore.Current = null;
            AssetDatabase.DeleteAsset(Root);
            ScenarioProjectIndex.Invalidate();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SaveFailure_RetainsExactRepairedSourceAndRetryKeepsIds(bool importFailure)
        {
            _buffer.ApplyText(_buffer.Text.Replace("id:second", "id:first"));
            _buffer.Reparse();
            string repaired = _buffer.Text;
            Assert.That(repaired, Does.Not.Contain("id:\"first\""));
            _store.FailWrite = !importFailure;
            _store.FailImport = importFailure;
            Assert.That(_buffer.TrySave(_store, _recovery, false, out _), Is.EqualTo(importFailure
                ? ScenarioBufferSaveResult.ImportFailed : ScenarioBufferSaveResult.WriteFailed));
            Assert.That(_recovery.Load(_guid).CurrentText, Is.EqualTo(repaired));
            Assert.That(_buffer.IsDirty, Is.True);
            _store.FailWrite = _store.FailImport = false;
            Assert.That(_buffer.TrySave(_store, _recovery, false, out string error), Is.EqualTo(ScenarioBufferSaveResult.Saved), error);
            Assert.That(File.ReadAllText(_buffer.AssetPath), Is.EqualTo(repaired));
            Assert.That(_recovery.Load(_guid), Is.Null);
        }

        [Test]
        public void NumericIds_KeepAdvancingAfterRemoveUndoRenameAndAllocatorReload()
        {
            string path = "Temp/ScenarioTextIdTests/" + _guid + ".json";
            ScenarioTextIdAllocations previous = ScenarioTextIdAllocations.Current;
            try
            {
                ScenarioTextIdAllocations.Replace(new ScenarioTextIdAllocations(path));
                const string source = "NAR: First\n@choice label:Leave target:End";
                string first = ScenarioStableIds.Rewrite(source, "Test", ScenarioStableIdAction.Add, out int count, _guid);
                Assert.That(count, Is.EqualTo(2));
                Assert.That(first, Does.StartWith("NAR: First|#1|"));
                Assert.That(first, Does.Contain("label:\"Leave|#2|\""));
                string removed = ScenarioStableIds.Rewrite(first, "Test", ScenarioStableIdAction.Remove, out _, _guid);
                Assert.That(removed, Does.Not.Contain("|#"));

                ScenarioTextIdAllocations.Replace(new ScenarioTextIdAllocations(path));
                string later = ScenarioStableIds.Rewrite(removed, "Renamed", ScenarioStableIdAction.Add, out _, _guid);
                Assert.That(later, Does.Contain("|#3|").And.Contain("|#4|"));
                // Restoring old source (Undo or recovery) must not rewind the persisted allocator.
                string afterUndo = ScenarioStableIds.Rewrite(first + "\nNAR: New", "Renamed", ScenarioStableIdAction.Add, out _, _guid);
                Assert.That(afterUndo, Does.EndWith("NAR: New|#5|"));
                string allDeleted = ScenarioStableIds.Rewrite("NAR: Replacement", "Renamed", ScenarioStableIdAction.Add, out _, _guid);
                Assert.That(allDeleted, Is.EqualTo("NAR: Replacement|#6|"));
                ScenarioStableIds.Rewrite("NAR: External|#42|", "Renamed", ScenarioStableIdAction.Remove, out _, _guid);
                string afterExternal = ScenarioStableIds.Rewrite("NAR: Next", "Renamed", ScenarioStableIdAction.Add, out _, _guid);
                Assert.That(afterExternal, Is.EqualTo("NAR: Next|#43|"));
            }
            finally
            {
                ScenarioTextIdAllocations.Replace(previous);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void AllocationFailure_PreservesCommandsAndBlocksSavingUntilRecordIsRepaired()
        {
            string path = "Temp/ScenarioTextIdTests/" + _guid + ".json";
            ScenarioTextIdAllocations previous = ScenarioTextIdAllocations.Current;
            FailingSourceStore files = new FailingSourceStore();
            try
            {
                ScenarioTextIdAllocations.Replace(new ScenarioTextIdAllocations(path, files));
                List<CommandBase> commands = new List<CommandBase> { new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Keep" } };
                files.FailWrite = true;
                Assert.Throws<IOException>(() => ScenarioStableIds.ChangeIds(commands, ScenarioStableIdAction.Add, _guid));
                Assert.That(((CommandTextDialogue)commands[0]).StableLineId, Is.Null);
                files.FailWrite = false;
                Assert.That(ScenarioStableIds.ChangeIds(commands, ScenarioStableIdAction.Add, _guid), Is.EqualTo(1));
                Assert.That(((CommandTextDialogue)commands[0]).StableLineId, Is.EqualTo("1"));
                string record = File.ReadAllText(path);
                File.WriteAllText(path, "{}");
                _buffer.ApplyText("NAR: Keep|#1|\nNAR: Copy|#1|");
                _buffer.Reparse();
                Assert.That(_buffer.HasErrors, Is.True);
                Assert.That(_buffer.Document.Diagnostics[0].Code, Is.EqualTo("SCN-TEXT-ID-ALLOCATION"));
                Assert.That(_buffer.TrySave(_store, _recovery, false, out _), Is.EqualTo(ScenarioBufferSaveResult.HasErrors));
                Assert.That(_buffer.Text, Is.EqualTo("NAR: Keep|#1|\nNAR: Copy|#1|"));
                File.WriteAllText(path, record);
                _buffer.Reparse();
                Assert.That(_buffer.HasErrors, Is.False);
                Assert.That(_buffer.Text, Is.EqualTo("NAR: Keep|#2|\nNAR: Copy|#3|"));
            }
            finally
            {
                ScenarioTextIdAllocations.Replace(previous);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        [Test]
        public void MoveAndUndo_RestoreSourceAndPermanentIdsTogether()
        {
            List<CommandBase> reordered = new List<CommandBase>(_buffer.Commands);
            (reordered[0], reordered[1]) = (reordered[1], reordered[0]);
            string before = _buffer.Text;
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(_buffer, "Move repeated dialogue");
            Assert.That(ScenarioTextDocumentEditor.TryMoveCommand(_buffer.Document, 0, 1, out string moved), Is.True);
            _buffer.ApplyCommandText(moved, reordered);
            Undo.FlushUndoRecordObjects();
            _buffer.Reparse();
            Assert.That(((CommandTextDialogue)_buffer.Commands[0]).LineId, Is.EqualTo("second"));
            Undo.PerformUndo();
            _buffer.Reparse();
            Assert.That(_buffer.Text, Is.EqualTo(before));
            Undo.PerformRedo();
            _buffer.Reparse();
            Assert.That(((CommandTextDialogue)_buffer.Commands[0]).LineId, Is.EqualTo("second"));
        }

        [Test]
        public void ExternalRepair_IsPersistentAndDoesNotOverwriteOpenEdits()
        {
            string duplicate = _buffer.Text.Replace("id:second", "id:first");
            File.WriteAllText(_buffer.AssetPath, duplicate);
            _buffer.ApplyText("NAR: Unsaved");
            Assert.That(ScenarioStableIds.ChangeSaved(ScenarioStableIdAction.RepairDuplicates, new[] { _buffer.AssetPath }), Is.Zero);
            Assert.That(File.ReadAllText(_buffer.AssetPath), Is.EqualTo(duplicate));
            _buffer.ReloadFrom(duplicate);
            Assert.That(ScenarioStableIds.ChangeSaved(ScenarioStableIdAction.RepairDuplicates, new[] { _buffer.AssetPath }), Is.EqualTo(2));
            string repaired = File.ReadAllText(_buffer.AssetPath);
            Assert.That(ScenarioStableIds.ChangeSaved(ScenarioStableIdAction.RepairDuplicates, new[] { _buffer.AssetPath }), Is.Zero);
            Assert.That(File.ReadAllText(_buffer.AssetPath), Is.EqualTo(repaired));
            Assert.That(AssetDatabase.AssetPathToGUID(_buffer.AssetPath), Is.EqualTo(_guid));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InspectorDuplication_RepairsSharedCommandsAndRepeatedOptionsOnce(bool stable)
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            scenario.ScenarioId = "CopiedCommands";
            scenario.Commands.Add(new CommandTextDialogue
            {
                SpeakerId = "NAR", DialogueLine = "Repeated dialogue", StableLineId = stable ? "original" : null
            });
            scenario.Commands.Add(new CommandChoice { Choices = new List<ChoiceEntry>
            {
                new ChoiceEntry { ChoiceId = "Repeat", Label = "Repeated choice", TextScenarioId = "End", StableLabelLineId = stable ? "original" : null }
            } });
            string path = Root + "/CopiedCommands.asset";
            AssetDatabase.CreateAsset(scenario, path);
            using SerializedObject serialized = new SerializedObject(scenario);
            serialized.FindProperty("Commands").InsertArrayElementAtIndex(0);
            serialized.ApplyModifiedProperties();
            serialized.Update();
            serialized.FindProperty("Commands").GetArrayElementAtIndex(2).FindPropertyRelative("Choices").InsertArrayElementAtIndex(0);
            serialized.ApplyModifiedProperties();
            bool shared = ReferenceEquals(scenario.Commands[0], scenario.Commands[1]);
            Assert.That(ScenarioStableIds.RepairAsset(scenario), Is.EqualTo(stable || shared),
                "Permanent duplicate IDs and shared command storage require repair.");
            Assert.That(scenario.Commands[0], Is.Not.SameAs(scenario.Commands[1]));
            Assert.That(ScenarioTextIds.Validate(scenario.Commands, out string error), Is.True, error);
            List<string> ids = ScenarioTextIds.GetLocations(scenario.Commands).ConvertAll(item => item.Id);
            Assert.That(new HashSet<string>(ids).Count, Is.EqualTo(stable ? 4 : 2),
                "Repaired permanent IDs are unique; copied text without one shares its content ID.");
            List<ChoiceEntry> options = ((CommandChoice)scenario.Commands[2]).Choices;
            Assert.That(options.ConvertAll(option => option.ChoiceId), Is.EqualTo(new[] { "Repeat", "Repeat" }),
                "Repair renumbers copied line IDs only; a copied gameplay choice ID is left for validation to report.");
            Assert.That(ScenarioStableIds.RepairAsset(scenario), Is.False, "Repair must converge after one update.");
            AssetDatabase.SaveAssetIfDirty(scenario);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            scenario = AssetDatabase.LoadAssetAtPath<SoScenario>(path);
            ScenarioTextIds.Apply(scenario.Commands);
            Assert.That(ScenarioTextIds.GetLocations(scenario.Commands).ConvertAll(item => item.Id), Is.EqualTo(ids));
            if (!stable) Assert.That(((CommandTextDialogue)scenario.Commands[0]).StableLineId, Is.Null.Or.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OldRecovery_ConvertsOnlyIdsForTheExactRecoveredText(bool changedText)
        {
            const string baseline = "NAR: Earlier unsaved edit";
            string text = changedText ? "NAR: Later unsaved edit" : baseline;
            string history = Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                Version = 1, SourceGuid = _guid, BaselineSource = baseline,
                SourceHash = ScenarioContentHash.Calculate(baseline),
                Active = new[] { new { Kind = "Dialogue", CommandIndex = 0, ChoiceIndex = -1, Id = "recovered" } }
            });
            string json = Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                AssetGuid = _guid, ScenarioId = "Test", CurrentText = text, IdentityVersion = 1, StagedIdsJson = history
            });
            Directory.CreateDirectory(_recovery.RootPath);
            string path = Path.Combine(_recovery.RootPath, _guid + ".json");
            File.WriteAllText(path, json);
            ScenarioRecoverySnapshot snapshot = _recovery.Load(_guid);
            CommandTextDialogue dialogue = (CommandTextDialogue)ScenarioTextParser.ParseDocument(snapshot.CurrentText, "Test").Commands[0];
            Assert.That(dialogue.DialogueLine, Is.EqualTo(changedText ? "Later unsaved edit" : "Earlier unsaved edit"));
            if (changedText) Assert.That(dialogue.StableLineId, Is.Null.Or.Empty);
            else Assert.That(dialogue.StableLineId, Is.EqualTo("recovered"));
            Assert.That(File.ReadAllText(path), Is.EqualTo(json), "Reading recovery never overwrites its original payload.");
        }

        private sealed class FailingSourceStore : ScenarioTextFileStore
        {
            public bool FailWrite;
            public bool FailImport;
            public override void WriteTextAtomic(string path, string text)
            {
                if (FailWrite) throw new IOException("Simulated source write failure");
                base.WriteTextAtomic(path, text);
            }
            public override void ImportAsset(string assetPath)
            {
                if (FailImport) throw new IOException("Simulated source import failure");
                base.ImportAsset(assetPath);
            }
        }
    }
}