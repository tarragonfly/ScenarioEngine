using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json;

using UnityEditor;
using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal sealed class ScenarioRename : IDisposable
    {
        internal const string RecoveryPath = "ProjectSettings/ScenarioRenameRecovery.json";

        [Serializable]
        private sealed class Backup
        {
            public string Path;
            public string Base64Bytes;
        }

        [Serializable]
        private sealed class Recovery
        {
            public int Version = 1;
            public string SourceGuid;
            public string OldId;
            public string NewId;
            public string OldPath;
            public string NewPath;
            public string IntermediatePath;
            public string DatabasePath;
            public string DatabaseGuid;
            public List<Backup> Files = new List<Backup>();
            public List<string> CompletedSteps = new List<string>();
            public List<string> Errors = new List<string>();
        }

        private readonly Recovery _recovery = new Recovery();
        private readonly ScenarioTextFileStore _store;
        private readonly Dictionary<string, string> _textChanges = new Dictionary<string, string>();
        private readonly Dictionary<string, SoScenario> _assetCopies = new Dictionary<string, SoScenario>();

        private readonly HashSet<string> _affectedGuids = new HashSet<string>();
        private readonly List<string> _referenceDescriptions = new List<string>();

        private ScenarioRename(ScenarioTextFileStore store) { _store = store; }

        public string Description => string.Join("\n", _recovery.Files.Select(file => file.Path)) +
            "\n\nReferences:\n" + string.Join("\n", _referenceDescriptions) +
            "\n\nScene/debug IDs, code lookups and external catalogs require separate review.";

        public static ScenarioRename Prepare(ScenarioProjectIndex index, string sourceGuid, string oldId,
            string newId, ScenarioTextFileStore store)
        {
            if (File.Exists(RecoveryPath)) throw new InvalidOperationException("Resolve the interrupted rename first: " + RecoveryPath);
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play Mode before renaming a scenario.");
            RequireSavedScenarioEdits();
            if (index.Diagnostics.Exists(diagnostic => diagnostic.Code == "SCN-ID-DUPLICATE"))
                throw new InvalidOperationException("Resolve duplicate scenario IDs before renaming references.");
            RequireValidScenarioFileName(newId);
            ScenarioRename rename = new ScenarioRename(store);
            try
            {
                rename.PlanRenamedPaths(sourceGuid, oldId, newId);
                foreach (ScenarioProjectIndexEntry entry in index.Entries)
                {
                    if (entry.AssetGuid != sourceGuid && string.Equals(entry.ScenarioId, newId, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Scenario ID is already in use: " + newId);
                    rename.StageAffectedScenario(entry);
                }
                if (!rename._affectedGuids.Contains(sourceGuid)) throw new InvalidOperationException("The selected scenario is absent from the current index.");
                rename.BackUpDatabase();
                rename.CheckSavedBaseline();
                return rename;
            }
            catch
            {
                rename.Dispose();
                throw;
            }
        }

        private static void RequireValidScenarioFileName(string newId)
        {
            if (!IsValidScenarioFileName(newId)) throw new InvalidOperationException("A valid scenario filename is required.");
        }

        private static bool IsValidScenarioFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == "..") return false;
            return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains("/") && !name.Contains("\\");
        }

        private void PlanRenamedPaths(string sourceGuid, string oldId, string newId)
        {
            Recovery recovery = _recovery;
            recovery.SourceGuid = sourceGuid;
            recovery.OldId = oldId;
            recovery.NewId = newId;
            recovery.OldPath = _store.ResolvePath(sourceGuid);
            if (string.IsNullOrEmpty(recovery.OldPath)) throw new IOException("The scenario no longer exists.");
            recovery.NewPath = Path.GetDirectoryName(recovery.OldPath).Replace('\\', '/') + "/" + newId + Path.GetExtension(recovery.OldPath);
            bool sameFilename = string.Equals(recovery.OldPath, recovery.NewPath, StringComparison.OrdinalIgnoreCase);
            if (!sameFilename && (File.Exists(recovery.NewPath) || File.Exists(recovery.NewPath + ".meta")))
                throw new IOException("The destination already exists: " + recovery.NewPath);
            if (sameFilename && recovery.OldPath != recovery.NewPath)
            {
                recovery.IntermediatePath = Path.GetDirectoryName(recovery.OldPath).Replace('\\', '/') +
                    "/__ScenarioRename_" + Guid.NewGuid().ToString("N") + Path.GetExtension(recovery.OldPath);
            }
        }

        private void StageAffectedScenario(ScenarioProjectIndexEntry entry)
        {
            bool selected = entry.AssetGuid == _recovery.SourceGuid;
            if (!selected && !ScenarioEditorWindow.HasReference(entry, _recovery.OldId)) return;
            string path = _store.ResolvePath(entry.AssetGuid);
            if (path != entry.AssetPath || !File.Exists(path)) throw new IOException("Refresh before renaming: " + entry.AssetPath);
            if (selected && entry.ScenarioId != _recovery.OldId) throw new InvalidOperationException("The selected scenario changed. Refresh before renaming.");
            _affectedGuids.Add(entry.AssetGuid);
            foreach (ScenarioReferenceUsage reference in entry.ReferenceUsages)
                if (reference.TargetId == _recovery.OldId)
                    _referenceDescriptions.Add(path + ": command " + reference.Range.CommandIndex +
                        ", line " + reference.Range.StartLine + ": " + reference.EdgeKind + " -> " + _recovery.NewId);
            BackUp(path);
            BackUp(path + ".meta");
            if (entry.SourceKind == ScenarioSourceKind.SoScenario)
                StageRenamedAssetScenario(entry, path, selected);
            else
                StageRenamedTextScenario(entry, path, selected);
        }

        private void StageRenamedAssetScenario(ScenarioProjectIndexEntry entry, string path, bool selected)
        {
            SoScenario asset = entry.Asset as SoScenario;
            if (asset == null || EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Save or discard asset edits before renaming: " + path);
            SoScenario copy = UnityEngine.Object.Instantiate(asset);
            _assetCopies.Add(entry.AssetGuid, copy);
            copy.name = selected ? _recovery.NewId : asset.name;
            if (selected) copy.ScenarioId = _recovery.NewId;
            foreach (CommandBase command in copy.Commands)
                ScenarioReferenceRenameHelper.RenameReferences(command, _recovery.OldId, _recovery.NewId);
            ValidateMigratedReferences(copy.Commands, _recovery.OldId, path);
        }

        private void StageRenamedTextScenario(ScenarioProjectIndexEntry entry, string path, bool selected)
        {
            string before = _store.ReadText(path);
            if (before != entry.SourceText) throw new InvalidOperationException("The source changed on disk. Refresh before renaming: " + path);
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(before, entry.ScenarioId);
            if (ScenarioDiagnostic.AnyErrors(document.Diagnostics))
                throw new InvalidOperationException("Fix syntax errors before renaming: " + path);
            ScenarioReferenceRenameHelper.TryRenameReferences(before, entry.ScenarioId, _recovery.OldId, _recovery.NewId, out string after);
            ScenarioTextDocument revised = ScenarioTextParser.ParseDocument(after, selected ? _recovery.NewId : entry.ScenarioId);
            if (ScenarioDiagnostic.AnyErrors(revised.Diagnostics))
                throw new InvalidOperationException("Reference migration produced invalid source: " + path);
            ValidateMigratedReferences(revised.Commands, _recovery.OldId, path);
            _textChanges.Add(entry.AssetGuid, after);
        }

        private void BackUpDatabase()
        {
            string path = ScenarioEngineSettings.instance.ScenarioDatabasePath;
            if (!IsAssetPath(path) || AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(path) == null)
                throw new InvalidOperationException("The scenario database was not found at " + path +
                    ". Fix its path in the Configuration window before renaming, so saves can follow the rename.");
            _recovery.DatabasePath = path;
            _recovery.DatabaseGuid = AssetDatabase.AssetPathToGUID(path);
            BackUp(path);
        }

        private void BackUp(string path)
        {
            _recovery.Files.Add(new Backup { Path = path, Base64Bytes = Convert.ToBase64String(File.ReadAllBytes(path)) });
        }

        private static void ValidateMigratedReferences(IReadOnlyList<CommandBase> commands, string oldId, string path)
        {
            foreach (ScenarioReferenceUsage reference in ScenarioSemanticAnalyzer.AnalyzeCommands(commands).References)
                if (reference.TargetId == oldId && commands[reference.Range.CommandIndex] is not CommandPlayTextScenario)
                    throw new InvalidOperationException("A reference could not be migrated at " + path + ", command " + reference.Range.CommandIndex);
        }

        private void CheckSavedBaseline()
        {
            RequireSavedScenarioEdits();
            foreach (string guid in _affectedGuids)
            {
                UnityEngine.Object asset = AssetDatabase.LoadMainAssetAtPath(_store.ResolvePath(guid));
                if (asset == null || EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Save or discard affected asset edits before renaming: " + _store.ResolvePath(guid));
            }
            if (_recovery.DatabasePath != null && AssetDatabase.AssetPathToGUID(_recovery.DatabasePath) != _recovery.DatabaseGuid)
                throw new IOException("The scenario database moved or was replaced. Refresh before renaming: " + _recovery.DatabasePath);
            if (_recovery.DatabasePath != null && EditorUtility.IsDirty(AssetDatabase.LoadMainAssetAtPath(_recovery.DatabasePath)))
                throw new InvalidOperationException("Save the scenario database before renaming: " + _recovery.DatabasePath);
            foreach (Backup file in _recovery.Files)
                if (!File.Exists(file.Path) || Convert.ToBase64String(File.ReadAllBytes(file.Path)) != file.Base64Bytes)
                    throw new IOException("A source or meta changed. Refresh before renaming: " + file.Path);
        }

        internal static void RequireSavedScenarioEdits()
        {
            foreach (ScenarioTextEditBuffer buffer in Resources.FindObjectsOfTypeAll<ScenarioTextEditBuffer>())
                if (buffer.IsDirty || buffer.HasExternalConflict)
                    throw new InvalidOperationException("Save or discard scenario edits before renaming: " + buffer.AssetPath);
            foreach (SoScenario asset in Resources.FindObjectsOfTypeAll<SoScenario>())
                if (EditorUtility.IsPersistent(asset) && EditorUtility.IsDirty(asset))
                    throw new InvalidOperationException("Save or discard scenario asset edits before renaming: " + AssetDatabase.GetAssetPath(asset));
        }

        public bool Apply(out string error)
        {
            error = null;
            bool recoveryWritten = false;
            try
            {
                if (File.Exists(RecoveryPath)) throw new IOException("An interrupted rename requires recovery: " + RecoveryPath);
                CheckSavedBaseline();
                WriteRecovery(_recovery);
                recoveryWritten = true;
                WriteStagedTextScenarios();
                SaveStagedAssetScenarios();
                MoveScenarioToRenamedPath();
                ReimportAndVerifyAffectedScenarios();
                RecordRenameInDatabase();
                File.Delete(RecoveryPath);
                ScenarioProjectIndex.Invalidate();
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                if (recoveryWritten)
                {
                    _recovery.Errors.Add(exception.ToString());
                    if (!Restore(_recovery, _store, out string restoreError))
                        error += "\nRecovery required: " + RecoveryPath + "\n" + restoreError;
                    else error += "\nThe original sources, paths and identities were restored.";
                }
                return false;
            }
        }

        private void WriteStagedTextScenarios()
        {
            foreach (KeyValuePair<string, string> change in _textChanges)
            {
                string path = _store.ResolvePath(change.Key);
                if (_store.ReadText(path) == change.Value) continue;
                _store.WriteTextAtomic(path, change.Value);
                RecordStep("Wrote source " + path);
            }
        }

        private void SaveStagedAssetScenarios()
        {
            foreach (KeyValuePair<string, SoScenario> change in _assetCopies)
            {
                SoScenario asset = AssetDatabase.LoadAssetAtPath<SoScenario>(_store.ResolvePath(change.Key));
                EditorUtility.CopySerialized(change.Value, asset);
                EditorUtility.SetDirty(asset);
                _store.SaveAsset(asset);
                RecordStep("Saved asset " + _store.ResolvePath(change.Key));
            }
        }

        private void MoveScenarioToRenamedPath()
        {
            if (!string.IsNullOrEmpty(_recovery.IntermediatePath))
            {
                _store.MoveAsset(_recovery.OldPath, _recovery.IntermediatePath);
                RecordStep("Moved to case-rename path " + _recovery.IntermediatePath);
            }
            if (_recovery.OldPath != _recovery.NewPath)
                _store.MoveAsset(_store.ResolvePath(_recovery.SourceGuid), _recovery.NewPath);
            RecordStep("Moved " + _recovery.OldPath + " to " + _recovery.NewPath);
        }

        private void ReimportAndVerifyAffectedScenarios()
        {
            foreach (string guid in _affectedGuids)
            {
                string path = _store.ResolvePath(guid);
                _store.ImportAsset(path);
                if (_textChanges.TryGetValue(guid, out string text))
                {
                    TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                    if (asset == null || asset.text != text)
                        throw new IOException("Source import verification failed: " + path);
                }
                else
                {
                    SoScenario asset = AssetDatabase.LoadAssetAtPath<SoScenario>(path);
                    SoScenario expected = _assetCopies[guid];
                    if (asset == null || asset.ScenarioId != expected.ScenarioId ||
                        JsonUtility.ToJson(asset) != JsonUtility.ToJson(expected))
                        throw new IOException("Serialized reference verification failed: " + path);
                }
                RecordStep("Verified " + path);
            }
        }

        private void RecordRenameInDatabase()
        {
            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(_recovery.DatabasePath);
            if (database == null || AssetDatabase.AssetPathToGUID(_recovery.DatabasePath) != _recovery.DatabaseGuid)
                throw new IOException("The scenario database is missing or was replaced: " + _recovery.DatabasePath);
            database.RecordRename(_recovery.OldId, _recovery.NewId);
            database.RenameCatalogEntry(_recovery.OldId, _recovery.NewId);
            EditorUtility.SetDirty(database);
            _store.SaveAsset(database);
            RecordStep("Recorded the rename in " + _recovery.DatabasePath);
        }

        private void RecordStep(string step)
        {
            _recovery.CompletedSteps.Add(step);
            WriteRecovery(_recovery);
        }

        private static void WriteRecovery(Recovery recovery)
        {
            string json = JsonConvert.SerializeObject(recovery, Formatting.Indented,
                new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeNonAscii });
            new ScenarioTextFileStore().WriteTextAtomic(RecoveryPath, json);
        }

        internal static bool RestorePending(out string error)
        {
            try
            {
                Recovery recovery = ReadPendingRecovery();
                RequireSavedEditsBeforeRestore(recovery);
                return Restore(recovery, ScenarioTextFileStore.Current, out error);
            }
            catch (Exception exception) { error = exception.Message; return false; }
        }

        private static Recovery ReadPendingRecovery()
        {
            Recovery recovery = JsonUtility.FromJson<Recovery>(File.ReadAllText(RecoveryPath));
            bool hasBackups = recovery?.Files != null && recovery.Files.Count > 0;
            bool hasStepAndErrorLists = recovery?.CompletedSteps != null && recovery.Errors != null;
            if (!hasBackups || !hasStepAndErrorLists || recovery.Version != 1)
                throw new InvalidOperationException("Invalid rename recovery. Restore its coherent sources/metas/history from version control: " + RecoveryPath);
            bool hasValidPaths = IsAssetPath(recovery.OldPath) && IsAssetPath(recovery.NewPath) &&
                                 (string.IsNullOrEmpty(recovery.IntermediatePath) || IsAssetPath(recovery.IntermediatePath));
            bool hasIds = !string.IsNullOrEmpty(recovery.SourceGuid) && !string.IsNullOrEmpty(recovery.OldId) &&
                          !string.IsNullOrEmpty(recovery.NewId);
            bool backsUpOldSource = recovery.Files.Exists(file => file?.Path == recovery.OldPath) &&
                                    recovery.Files.Exists(file => file?.Path == recovery.OldPath + ".meta");
            if (!hasValidPaths || !hasIds || !backsUpOldSource)
                throw new InvalidOperationException("Invalid source paths in rename recovery: " + RecoveryPath);
            RequireCoherentBackups(recovery);
            return recovery;
        }

        private static void RequireCoherentBackups(Recovery recovery)
        {
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Backup file in recovery.Files)
            {
                if (file == null || !IsAssetPath(file.Path) || file.Base64Bytes == null || !paths.Add(file.Path))
                    throw new InvalidOperationException("Invalid backup in rename recovery: " + RecoveryPath);
                Convert.FromBase64String(file.Base64Bytes);
            }
        }

        private static void RequireSavedEditsBeforeRestore(Recovery recovery)
        {
            foreach (ScenarioTextEditBuffer buffer in Resources.FindObjectsOfTypeAll<ScenarioTextEditBuffer>())
                if (buffer.IsDirty) throw new InvalidOperationException("Save or copy unsaved scenario edits before restoring a rename.");
            foreach (Backup file in recovery.Files)
            {
                UnityEngine.Object asset = AssetDatabase.LoadMainAssetAtPath(file.Path);
                if (asset != null && EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Save or copy unsaved asset edits before restoring: " + file.Path);
            }
            UnityEngine.Object renamedAsset = AssetDatabase.LoadMainAssetAtPath(recovery.NewPath);
            if (renamedAsset != null && EditorUtility.IsDirty(renamedAsset))
                throw new InvalidOperationException("Save or copy unsaved asset edits before restoring: " + recovery.NewPath);
        }

        private static bool Restore(Recovery recovery, ScenarioTextFileStore store, out string error)
        {
            List<string> errors = new List<string>();
            MoveRenamedScenarioBack(recovery, store, errors);
            bool originalPathRestored = store.ResolvePath(recovery.SourceGuid) == recovery.OldPath;
            bool databaseMoved = HasDatabaseMoved(recovery, store, errors);
            RestoreBackedUpBytes(recovery, store, originalPathRestored, databaseMoved, errors);
            ReimportAndVerifyRestoredFiles(recovery, store, databaseMoved, errors);
            if (errors.Count == 0)
            {
                try { File.Delete(RecoveryPath); }
                catch (Exception exception) { errors.Add(exception.Message); }
            }
            if (errors.Count > 0)
            {
                recovery.Errors.AddRange(errors);
                try { WriteRecovery(recovery); }
                catch (Exception exception) { errors.Add("Could not update recovery; existing backup retained: " + exception.Message); }
            }
            ScenarioProjectIndex.Invalidate();
            error = string.Join("\n", errors);
            return errors.Count == 0;
        }

        private static void MoveRenamedScenarioBack(Recovery recovery, ScenarioTextFileStore store, List<string> errors)
        {
            string currentPath = store.ResolvePath(recovery.SourceGuid);
            if (currentPath == recovery.OldPath) return;
            try
            {
                if (string.IsNullOrEmpty(currentPath) || (currentPath != recovery.NewPath && currentPath != recovery.IntermediatePath))
                    throw new IOException("The original source GUID is missing or moved elsewhere: " + recovery.SourceGuid);
                if (string.Equals(currentPath, recovery.OldPath, StringComparison.OrdinalIgnoreCase))
                {
                    store.MoveAsset(currentPath, recovery.IntermediatePath);
                    currentPath = recovery.IntermediatePath;
                }
                store.MoveAsset(currentPath, recovery.OldPath);
            }
            catch (Exception exception) { errors.Add("Restore path: " + exception.Message); }
        }

        private static bool HasDatabaseMoved(Recovery recovery, ScenarioTextFileStore store, List<string> errors)
        {
            if (string.IsNullOrEmpty(recovery.DatabaseGuid)) return false;
            string currentPath = store.ResolvePath(recovery.DatabaseGuid);
            if (currentPath == recovery.DatabasePath) return false;
            errors.Add("The scenario database moved from " + recovery.DatabasePath + " to " +
                (string.IsNullOrEmpty(currentPath) ? "(missing)" : currentPath) +
                " after the rename was interrupted. Move it back, then recover again.");
            return true;
        }

        private static void RestoreBackedUpBytes(Recovery recovery, ScenarioTextFileStore store, bool originalPathRestored,
            bool databaseMoved, List<string> errors)
        {
            foreach (Backup file in recovery.Files)
            {
                if (!originalPathRestored && (file.Path == recovery.OldPath || file.Path == recovery.OldPath + ".meta")) continue;
                if (databaseMoved && file.Path == recovery.DatabasePath) continue;
                try { store.WriteBytesAtomic(file.Path, Convert.FromBase64String(file.Base64Bytes)); }
                catch (Exception exception) { errors.Add(file.Path + ": " + exception.Message); }
            }
        }

        private static void ReimportAndVerifyRestoredFiles(Recovery recovery, ScenarioTextFileStore store,
            bool databaseMoved, List<string> errors)
        {
            foreach (Backup file in recovery.Files)
            {
                if (file.Path.EndsWith(".meta", StringComparison.Ordinal)) continue;
                if (databaseMoved && file.Path == recovery.DatabasePath) continue;
                try
                {
                    store.ImportAsset(file.Path);
                    if (Convert.ToBase64String(File.ReadAllBytes(file.Path)) != file.Base64Bytes)
                        throw new IOException("Restored bytes do not match the backup.");
                }
                catch (Exception exception) { errors.Add(file.Path + ": " + exception.Message); }
            }
        }

        private static bool IsAssetPath(string path)
        {
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal) &&
                !path.Contains("\\") && !path.Contains(":") && !path.Split('/').Contains("..");
        }

        [MenuItem("Tools/Scenario Engine/Recover Interrupted Rename")]
        private static void RecoverFromMenu()
        {
            if (!File.Exists(RecoveryPath))
            {
                EditorUtility.DisplayDialog("Scenario Rename Recovery", "No interrupted rename was found.", "OK");
                return;
            }
            if (!EditorUtility.DisplayDialog("Restore Interrupted Rename",
                    "Copy any newer saved edits elsewhere first. This restores every file listed in " + RecoveryPath + " to its pre-rename bytes.", "Restore Original Files", "Cancel")) return;
            bool restored = RestorePending(out string error);
            EditorUtility.DisplayDialog("Scenario Rename Recovery", restored ? "Original files restored. Validate All Scenarios before publishing." : error, "OK");
        }

        public void Dispose()
        {
            foreach (SoScenario copy in _assetCopies.Values) UnityEngine.Object.DestroyImmediate(copy);
        }
    }
}