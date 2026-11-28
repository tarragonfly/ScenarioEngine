using System;
using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal enum ScenarioBufferSaveResult
    {
        Saved,
        /// <summary>Content saved and the baseline updated, but the recovery snapshot could not be removed.</summary>
        SavedWithRecoveryError,
        NotDirty,
        HasErrors,
        MissingAsset,
        ExternalConflict,
        ResolveFailed,
        ReadFailed,
        WriteFailed,
        ImportFailed,
    }

    /// <summary>Describes how a recovery snapshot relates to the text currently saved on disk.</summary>
    internal enum ScenarioRecoveryBaselineState
    {
        MatchesSaved,
        SavedChanged,
        SavedMissing,
        Unknown,
    }

    /// <summary>
    /// Working buffer for one text scenario. Authoritative until Save or Discard.
    /// Tracks identity by GUID plus last known path so moves and renames save safely.
    /// </summary>
    internal sealed class ScenarioTextEditBuffer : ScriptableObject
    {
        public string AssetGuid;
        public string AssetPath;
        public string ScenarioId;
        [TextArea(3, 20)] public string Text;
        [NonSerialized] public string SourceText;
        [NonSerialized] public string DiskText;
        [NonSerialized] public bool OwnsRecovery;
        [NonSerialized] public ScenarioTextDocument Document;
        [NonSerialized] public ScenarioWorkingBufferValidation WorkingValidation;
        [SerializeReference] public List<CommandBase> Commands = new List<CommandBase>();
        [SerializeField] private bool _sourceImportPending;
        public bool HasResolvedIds => !HasErrors && ScenarioTextIds.Validate(Commands, out _);
        public bool IsTextDirty => !string.Equals(Text ?? string.Empty, SourceText ?? string.Empty, StringComparison.Ordinal);
        public bool HasPendingSourceImport => _sourceImportPending;

        public bool IsDirty => IsTextDirty || _sourceImportPending;

        public bool HasExternalConflict => DiskText != null;

        /// <summary>
        /// True when the working text cannot be parsed into a coherent command list. Semantic
        /// problems (unknown speaker, missing target, undeclared variable) stay visible as
        /// diagnostics but never block saving work in progress.
        /// </summary>
        public bool HasErrors => Document != null && ScenarioDiagnostic.AnyErrors(Document.Diagnostics);

        public string BaselineHash => ScenarioContentHash.Calculate(SourceText);

        public void Load(string assetGuid, string assetPath, string scenarioId, string savedText)
        {
            if (!string.Equals(AssetGuid, assetGuid, StringComparison.Ordinal)) OwnsRecovery = false;
            AssetGuid = assetGuid;
            AssetPath = assetPath;
            ScenarioId = scenarioId;
            Text = savedText ?? string.Empty;
            SourceText = Text;
            DiskText = null;
            WorkingValidation = null;
            _sourceImportPending = false;
        }

        public void ApplyText(string text)
        {
            Text = text ?? string.Empty;
        }

        public void MarkSaved(string text)
        {
            Text = text ?? string.Empty;
            SourceText = Text;
            DiskText = null;
        }

        public void ReloadFrom(string text)
        {
            Load(AssetGuid, AssetPath, ScenarioId, text);
        }

        public void RestoreBaseline()
        {
            Text = SourceText ?? string.Empty;
            DiskText = null;
        }

        public void SetExternalConflict(string diskText)
        {
            DiskText = diskText ?? string.Empty;
        }

        public void ClearExternalConflict()
        {
            DiskText = null;
        }

        public void Reparse(TextAsset sourceAsset = null)
        {
            Document = ScenarioTextParser.ParseDocument(Text ?? string.Empty, ScenarioId, sourceAsset);
            if (!HasErrors)
            {
                try
                {
                    string repaired = ScenarioStableIds.Rewrite(Text, ScenarioId, ScenarioStableIdAction.RepairDuplicates, out _, AssetGuid);
                    if (repaired != Text)
                    {
                        Text = repaired;
                        Document = ScenarioTextParser.ParseDocument(Text, ScenarioId, sourceAsset);
                    }
                }
                catch (Exception exception)
                {
                    Document.AddDiagnostic(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                        "SCN-TEXT-ID-ALLOCATION", exception.Message, AssetPath));
                }
            }
            Commands.Clear();
            Commands.AddRange(Document.Commands);
            EnrichDocumentDiagnostics();
        }

        internal bool ApplyCommandText(string text, IReadOnlyList<CommandBase> knownCommands)
        {
            Text = text;
            try
            {
                ScenarioStableIds.ChangeIds(knownCommands, ScenarioStableIdAction.RepairDuplicates, AssetGuid);
                Text = ScenarioStableIds.WriteIds(text, ScenarioId, knownCommands);
                return true;
            }
            catch (Exception exception)
            {
                // Keep the author's edit. Reparse reports the allocation failure and blocks saving.
                Reparse();
                if (!HasErrors)
                    Document.AddDiagnostic(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                        "SCN-TEXT-ID-WRITE", exception.Message, AssetPath));
                return false;
            }
        }

        internal void ApplyVisualCommandEdit(ScenarioTextDocument document)
        {
            if (!ApplyCommandText(document.Text, Commands)) return;
            Document = Text == document.Text ? document : ScenarioTextParser.ParseDocument(Text, ScenarioId);
            ScenarioTextIds.Apply(Commands);
            EnrichDocumentDiagnostics();
        }

        public ScenarioRecoverySnapshot CreateSnapshot()
        {
            return new ScenarioRecoverySnapshot
            {
                AssetGuid = AssetGuid,
                LastPath = AssetPath,
                BaselineHash = ScenarioContentHash.Calculate(SourceText),
                CurrentText = Text ?? string.Empty,
                TimestampUtc = DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                ScenarioId = ScenarioId,
            };
        }

        internal void RestoreSnapshot(ScenarioRecoverySnapshot snapshot)
        {
            ApplyText(snapshot.CurrentText);
            Reparse();
        }

        /// <summary>
        /// Compares a recovery snapshot against the text currently saved for its GUID.
        /// The snapshot stores only a baseline hash, so a mismatch means the original
        /// baseline is unavailable and must be reported as such.
        /// </summary>
        public static ScenarioRecoveryBaselineState CompareBaseline(ScenarioRecoverySnapshot snapshot,
            ScenarioTextFileStore store, out string savedText)
        {
            savedText = null;
            if (snapshot == null || store == null) return ScenarioRecoveryBaselineState.Unknown;
            string resolvedPath = store.ResolvePath(snapshot.AssetGuid);
            if (string.IsNullOrEmpty(snapshot.AssetGuid) || string.IsNullOrEmpty(resolvedPath) ||
                !store.FileExists(resolvedPath))
                return ScenarioRecoveryBaselineState.SavedMissing;
            savedText = store.ReadText(resolvedPath) ?? string.Empty;
            if (string.IsNullOrEmpty(snapshot.BaselineHash)) return ScenarioRecoveryBaselineState.Unknown;
            return string.Equals(snapshot.BaselineHash, ScenarioContentHash.Calculate(savedText),
                StringComparison.Ordinal)
                ? ScenarioRecoveryBaselineState.MatchesSaved
                : ScenarioRecoveryBaselineState.SavedChanged;
        }

        /// <summary>
        /// One save path for every close decision. Resolves the current GUID path first,
        /// writes transactionally, and never updates the baseline before the write succeeds.
        /// A recovery failure is reported separately and never hides the original failure.
        /// </summary>
        public ScenarioBufferSaveResult TrySave(ScenarioTextFileStore store, ScenarioRecoveryStore recovery,
            bool overwriteDisk, out string error)
        {
            error = null;
            if (store == null) throw new ArgumentNullException(nameof(store));
            Reparse();
            if (!IsDirty)
            {
                ClearExternalConflict();
                return ScenarioBufferSaveResult.NotDirty;
            }

            if (HasErrors)
            {
                error = "Fix source errors before saving this scenario.";
                return ScenarioBufferSaveResult.HasErrors;
            }

            string resolvedPath;
            try
            {
                resolvedPath = store.ResolvePath(AssetGuid);
            }
            catch (Exception exception)
            {
                return FailSave(ScenarioBufferSaveResult.ResolveFailed,
                    $"Could not find the original scenario file. Your edits have been kept. Details: {exception.Message}", recovery, out error);
            }

            if (string.IsNullOrEmpty(AssetGuid) || string.IsNullOrEmpty(resolvedPath))
                return FailSave(ScenarioBufferSaveResult.MissingAsset, "The .scn asset no longer exists.", recovery, out error);

            AssetPath = resolvedPath;

            try
            {
                if (store.FileExists(resolvedPath))
                {
                    string diskText = store.ReadText(resolvedPath) ?? string.Empty;
                    if (!overwriteDisk && !string.Equals(diskText, SourceText ?? string.Empty, StringComparison.Ordinal))
                    {
                        SetExternalConflict(diskText);
                        return FailSave(ScenarioBufferSaveResult.ExternalConflict,
                            $"'{resolvedPath}' was edited outside Unity after you opened it. Compare the two versions before saving.",
                            recovery, out error);
                    }
                }
            }
            catch (Exception exception)
            {
                return FailSave(ScenarioBufferSaveResult.ReadFailed, $"Read '{resolvedPath}' failed: {exception.Message}", recovery, out error);
            }

            bool sourceWritten = IsTextDirty;
            try
            {
                if (sourceWritten) store.WriteTextAtomic(resolvedPath, Text ?? string.Empty);
            }
            catch (Exception exception)
            {
                return FailSave(ScenarioBufferSaveResult.WriteFailed, $"Write '{resolvedPath}' failed: {exception.Message}", recovery, out error);
            }

            MarkSaved(Text);
            _sourceImportPending |= sourceWritten;
            try
            {
                if (_sourceImportPending) store.ImportAsset(resolvedPath);
                _sourceImportPending = false;
            }
            catch (Exception exception)
            {
                return FailSave(ScenarioBufferSaveResult.ImportFailed, $"Import '{resolvedPath}' failed: {exception.Message}", recovery, out error);
            }

            return FinishSnapshotCleanup(recovery, ref error);
        }

        /// <summary>
        /// Writes this buffer to a new destination. The original GUID's snapshot is removed
        /// only after the destination write, import, and GUID resolution all succeed, so a
        /// failed Save As never destroys the usable recovery copy.
        /// </summary>
        public ScenarioBufferSaveResult TrySaveAs(ScenarioTextFileStore store, ScenarioRecoveryStore recovery,
            string destinationPath, out string error)
        {
            error = null;
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (string.IsNullOrWhiteSpace(destinationPath))
            {
                error = "A destination path is required for Save As.";
                return ScenarioBufferSaveResult.WriteFailed;
            }

            string originalGuid = AssetGuid;
            bool ownedOriginalRecovery = OwnsRecovery;
            try
            {
                store.WriteTextAtomic(destinationPath, Text ?? string.Empty);
            }
            catch (Exception exception)
            {
                return FailSave(ScenarioBufferSaveResult.WriteFailed, $"Write '{destinationPath}' failed: {exception.Message}", recovery, out error);
            }

            try
            {
                store.ImportAsset(destinationPath);
            }
            catch (Exception exception)
            {
                return FailSave(ScenarioBufferSaveResult.ImportFailed, $"Import '{destinationPath}' failed: {exception.Message}", recovery, out error);
            }

            string destinationGuid;
            try
            {
                destinationGuid = store.GetGuid(destinationPath);
            }
            catch (Exception exception)
            {
                return FailSave(ScenarioBufferSaveResult.ResolveFailed,
                    $"Unity could not find the new scenario file '{destinationPath}'. Your edits have been kept. Details: {exception.Message}",
                    recovery, out error);
            }

            if (string.IsNullOrEmpty(destinationGuid))
                return FailSave(ScenarioBufferSaveResult.ResolveFailed,
                    $"Unity has not registered '{destinationPath}' as a scenario file. Your edits are still open under the original scenario. Refresh the project and try Save As again.",
                    recovery, out error);

            string destinationId = System.IO.Path.GetFileNameWithoutExtension(destinationPath);
            Load(destinationGuid, destinationPath, destinationId, Text);
            Reparse();

            if (string.Equals(originalGuid, destinationGuid, StringComparison.Ordinal))
                return FinishSnapshotCleanup(recovery, ref error);

            if (string.IsNullOrEmpty(originalGuid) || !ownedOriginalRecovery)
                return ScenarioBufferSaveResult.Saved;
            try
            {
                recovery?.Remove(originalGuid);
            }
            catch (Exception exception)
            {
                error = $"The scenario was saved to '{destinationPath}', but the recovery copy for " +
                        $"the original scenario could not be removed: {exception.Message}";
                return ScenarioBufferSaveResult.SavedWithRecoveryError;
            }

            return ScenarioBufferSaveResult.Saved;
        }

        /// <summary>
        /// Writes a recovery snapshot. Returns false instead of throwing so a recovery
        /// failure can never replace an already reported save failure. An existing snapshot
        /// this buffer did not create or restore is left untouched until the writer resolves
        /// it through Restore or Discard Recovery.
        /// </summary>
        public bool PersistRecovery(ScenarioRecoveryStore recovery, out string error)
        {
            error = null;
            if (recovery == null || !IsDirty) return true;
            if (!OwnsRecovery && recovery.Load(AssetGuid) != null) return true;
            try
            {
                recovery.Save(CreateSnapshot());
                OwnsRecovery = true;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        /// <summary>
        /// Removes the recovery snapshot this buffer owns. An existing snapshot this buffer
        /// did not create or restore survives until explicit Discard Recovery. Returns false
        /// when the snapshot could not be deleted.
        /// </summary>
        public bool ClearRecovery(ScenarioRecoveryStore recovery, out string error)
        {
            error = null;
            if (recovery == null || string.IsNullOrEmpty(AssetGuid)) return true;
            if (!OwnsRecovery && recovery.Load(AssetGuid) != null) return true;
            try
            {
                recovery.Remove(AssetGuid);
                OwnsRecovery = false;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        private ScenarioBufferSaveResult FinishSnapshotCleanup(ScenarioRecoveryStore recovery, ref string error)
        {
            if (ClearRecovery(recovery, out string cleanupError)) return ScenarioBufferSaveResult.Saved;
            error = "The scenario was saved, but its old recovery copy could not be removed: " + cleanupError;
            return ScenarioBufferSaveResult.SavedWithRecoveryError;
        }

        /// <summary>The save failed: the message goes out and the edits get a recovery copy, with a note when even that fails.</summary>
        private ScenarioBufferSaveResult FailSave(ScenarioBufferSaveResult result, string message,
            ScenarioRecoveryStore recovery, out string error)
        {
            error = message;
            if (!PersistRecovery(recovery, out string recoveryError))
                error += $" Your unsaved changes could not be backed up: {recoveryError}";
            return result;
        }

        private void EnrichDocumentDiagnostics()
        {
            if (Document == null) return;
            IReadOnlyList<ScenarioDiagnostic> diagnostics = Document.Diagnostics;
            for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Count; diagnosticIndex++)
            {
                ScenarioDiagnostic diagnostic = diagnostics[diagnosticIndex];
                if (string.IsNullOrEmpty(diagnostic.AssetPath)) diagnostic.AssetPath = AssetPath;
                if (diagnostic.CommandIndex < 0 && diagnostic.Line > 0 &&
                    TryFindCommandIndexForLine(diagnostic.Line, out int commandIndex))
                    diagnostic.CommandIndex = commandIndex;
            }
        }

        private bool TryFindCommandIndexForLine(int line, out int commandIndex)
        {
            commandIndex = -1;
            IReadOnlyList<ScenarioTextDocumentNode> nodes = Document.Nodes;
            for (int nodeIndex = 0; nodeIndex < nodes.Count; nodeIndex++)
            {
                ScenarioTextDocumentNode node = nodes[nodeIndex];
                if (node.CommandIndex < 0) continue;
                if (line < node.Span.StartLine || line > node.Span.EndLine) continue;
                commandIndex = node.CommandIndex;
                return true;
            }

            return false;
        }
    }
}