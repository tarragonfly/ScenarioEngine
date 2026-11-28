using System;
using System.IO;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    // Moving between scenarios and steps: Back and Forward, selecting scenarios, and jumping to links, problems and search results.
    public sealed partial class ScenarioEditorWindow
    {
        internal bool GoToLocation(ScenarioNavigationLocation location)
        {
            if (location == null || string.IsNullOrEmpty(location.ScenarioId)) return false;
            ScenarioNavigationLocation departure = CaptureCurrentLocation();
            if (!SelectScenario(location)) return false;
            if (!_navigatingHistory) _navigationHistory.RecordWithPrevious(departure, location);
            RefreshNavigationButtons();
            return true;
        }

        /// <summary>
        /// Captures the actual departure location: the selected command and the source caret
        /// when the source view is available, plus asset identity for duplicate-ID safety.
        /// </summary>
        internal ScenarioNavigationLocation CaptureCurrentLocation()
        {
            if (string.IsNullOrEmpty(_selectedScenarioId)) return null;
            string assetGuid = _textBuffer != null ? _textBuffer.AssetGuid : null;
            if (assetGuid == null && _selectedEntry != null)
                assetGuid = FileStore.GetGuid(_selectedEntry.AssetPath);
            string assetPath = (_textBuffer != null ? _textBuffer.AssetPath : null) ?? _selectedEntry?.AssetPath;
            int line = 0;
            int column = 0;
            if (EditAsText.Field != null && _textBuffer != null)
            {
                string text = _textBuffer.Text ?? string.Empty;
                int caret = Math.Max(0, Math.Min(EditAsText.Field.cursorIndex, text.Length));
                line = 1;
                column = 1;
                for (int index = 0; index < caret; index++)
                {
                    if (text[index] == '\n')
                    {
                        line++;
                        column = 1;
                    }
                    else
                    {
                        column++;
                    }
                }
            }

            return new ScenarioNavigationLocation(_selectedScenarioId, _selectedCommandIndex, line, column,
                assetGuid, assetPath);
        }

        internal void GoBack()
        {
            if (!_navigationHistory.PeekBack(out ScenarioNavigationLocation destination)) return;
            ApplyHistoryLocation(destination, isBack: true);
        }

        internal void GoForward()
        {
            if (!_navigationHistory.PeekForward(out ScenarioNavigationLocation destination)) return;
            ApplyHistoryLocation(destination, isBack: false);
        }

        /// <summary>
        /// Opens a history destination and commits the history only when navigation succeeds.
        /// Cancellation or failure leaves history, tree selection, and visible selection unchanged.
        /// </summary>
        internal void ApplyHistoryLocation(ScenarioNavigationLocation location, bool isBack)
        {
            ScenarioNavigationLocation departure = CaptureCurrentLocation();
            bool wasNavigating = _navigatingHistory;
            _navigatingHistory = true;
            bool opened;
            try
            {
                opened = SelectScenario(location);
            }
            finally
            {
                _navigatingHistory = wasNavigating;
            }

            if (opened)
            {
                if (isBack) _navigationHistory.CommitBack(departure, location);
                else _navigationHistory.CommitForward(departure, location);
            }

            RefreshNavigationButtons();
        }

        internal void RefreshNavigationButtons()
        {
            if (_backButton != null) _backButton.SetEnabled(_navigationHistory.CanGoBack);
            if (_forwardButton != null) _forwardButton.SetEnabled(_navigationHistory.CanGoForward);
        }

        internal bool SelectScenario(string scenarioId, int commandIndex = -1, int line = 0, int column = 0)
        {
            return SelectScenario(new ScenarioNavigationLocation(scenarioId, commandIndex, line, column));
        }

        /// <summary>
        /// Selects a scenario and command or source location. Cancellation leaves selection
        /// and state unchanged. Duplicate scenario IDs stay distinct because identity is
        /// compared by GUID and path before the scenario ID.
        /// </summary>
        internal bool SelectScenario(ScenarioNavigationLocation location)
        {
            if (location == null || string.IsNullOrEmpty(location.ScenarioId)) return false;
            string scenarioId = location.ScenarioId;
            ScenarioProjectIndexEntry destination = ResolveDestinationEntry(location);
            bool sameAsset = IsSameAsset(location, destination);

            if (!sameAsset)
            {
                // Selecting another asset always passes through the close decision, including
                // navigation to a different asset that shares this scenario ID.
                if (!TryCloseTextBuffer()) return false;
                CloseTextEditor();
                _selectedScenarioId = scenarioId;
                _selectedCommandIndex = location.CommandIndex;
                EditAsText.ForgetPendingFocus();
                StepInspector.CloseSerializedScenario();
                DisposeTextBuffer();
            }
            else if (location.CommandIndex >= 0)
            {
                // Same asset: never replace the buffer; only redirect the visible selection.
                _selectedCommandIndex = location.CommandIndex;
            }

            if (destination != null)
            {
                _selectedEntry = destination;
            }
            else if (!sameAsset)
            {
                // The requested scenario cannot be opened. The close decision above stands,
                // but navigation reports failure so history is never committed.
                _selectedEntry = null;
                return false;
            }

            if (_selectedEntry != null && _selectedEntry.SourceKind == ScenarioSourceKind.TextScenario)
                CreateTextBuffer();
            RebuildCommandArea();
            Links.Rebuild();
            Problems.Rebuild();
            Search.Rebuild(rebuildUnfilteredTree: true);
            ScrollSelectedCommandIntoView();
            if (location.Line > 0)
            {
                if (_selectedEntry != null && _selectedEntry.SourceKind == ScenarioSourceKind.TextScenario)
                    OpenTextEditor();
                EditAsText.FocusLine(location.Line, location.Column);
            }

            return true;
        }

        private bool IsSameAsset(ScenarioNavigationLocation location, ScenarioProjectIndexEntry destination)
        {
            if (_textBuffer == null) return false;
            if (!string.IsNullOrEmpty(location.AssetGuid) &&
                string.Equals(_textBuffer.AssetGuid, location.AssetGuid, StringComparison.Ordinal))
                return true;
            if (!string.IsNullOrEmpty(location.AssetPath) &&
                string.Equals(_textBuffer.AssetPath, location.AssetPath, StringComparison.Ordinal))
                return true;
            if (destination != null)
            {
                // A resolved destination is authoritative: a GUID mismatch must not fall
                // through to a scenario-ID match.
                string destinationGuid = FileStore.GetGuid(destination.AssetPath);
                return !string.IsNullOrEmpty(destinationGuid) &&
                       string.Equals(_textBuffer.AssetGuid, destinationGuid, StringComparison.Ordinal);
            }

            // Without a resolved destination a matching scenario ID is the best available signal.
            return string.IsNullOrEmpty(location.AssetGuid) && string.IsNullOrEmpty(location.AssetPath) &&
                   string.Equals(_textBuffer.ScenarioId, location.ScenarioId, StringComparison.Ordinal);
        }

        private ScenarioProjectIndexEntry ResolveDestinationEntry(ScenarioNavigationLocation location)
        {
            if (_index == null) return null;
            if (!string.IsNullOrEmpty(location.AssetGuid))
            {
                string path = FileStore.ResolvePath(location.AssetGuid);
                if (!string.IsNullOrEmpty(path))
                {
                    ScenarioProjectIndexEntry byPath = FindEntryByAssetPath(path);
                    if (byPath != null) return byPath;
                }
            }

            if (!string.IsNullOrEmpty(location.AssetPath))
            {
                ScenarioProjectIndexEntry byPath = FindEntryByAssetPath(location.AssetPath);
                if (byPath != null) return byPath;
            }

            return _index.TryGetEntry(location.ScenarioId, out ScenarioProjectIndexEntry byId) ? byId : null;
        }

        internal void ScrollSelectedCommandIntoView()
        {
            if (_commandList == null || _selectedCommandIndex < 0 ||
                _selectedCommandIndex >= _commandCards.Count)
                return;
            _commandList.ScrollTo(_commandCards[_selectedCommandIndex]);
        }

        internal void NavigateReference(ScenarioReference reference, bool incoming)
        {
            if (reference == null) return;
            string targetId = incoming ? reference.SourceId : reference.TargetId;
            bool targetExists = !string.IsNullOrWhiteSpace(targetId) && _index != null &&
                                _index.TryGetEntry(targetId, out _);
            if (targetExists)
            {
                GoToLocation(CreateLinkLocation(targetId, incoming ? reference.Location : null));
                return;
            }

            // A missing target stays actionable by selecting the source reference instead.
            GoToLocation(CreateLinkLocation(reference.SourceId, reference.Location));
        }

        /// <summary>Opens a scenario at the step and line where a link is written, or at its start when that is unknown.</summary>
        private static ScenarioNavigationLocation CreateLinkLocation(string scenarioId, ScenarioDiagnostic linkLocation)
        {
            if (linkLocation == null) return new ScenarioNavigationLocation(scenarioId);
            return new ScenarioNavigationLocation(scenarioId, linkLocation.CommandIndex, linkLocation.Line,
                linkLocation.StartColumn);
        }

        internal void NavigateBufferReference(ScenarioReferenceUsage usage)
        {
            if (usage == null) return;
            bool targetExists = !string.IsNullOrWhiteSpace(usage.TargetId) && _index != null &&
                                _index.TryGetEntry(usage.TargetId, out _);
            if (targetExists)
            {
                GoToLocation(ScenarioNavigationLocation.ForCommand(usage.TargetId, -1));
                return;
            }

            GoToLocation(usage.Range == null
                ? new ScenarioNavigationLocation(_selectedScenarioId)
                : new ScenarioNavigationLocation(_selectedScenarioId, usage.Range.CommandIndex, usage.Range.StartLine,
                    usage.Range.StartColumn));
        }

        internal void NavigateDiagnosticRow(ScenarioDiagnosticRow row)
        {
            if (row?.Diagnostic == null) return;
            NavigateDiagnostic(row.Diagnostic, row.ScenarioId);
        }

        /// <summary>
        /// Opens the source behind a diagnostic. Configuration diagnostics route to the
        /// settings surface, text diagnostics open through a safe source view that respects
        /// any dirty buffer, and missing files stay actionable with a clear explanation.
        /// </summary>
        internal void NavigateDiagnostic(ScenarioDiagnostic diagnostic, string scenarioId = null)
        {
            if (diagnostic == null) return;
            if (ScenarioDiagnosticRows.Classify(diagnostic.Code) == ScenarioDiagnosticCategory.Configuration)
            {
                SettingsService.OpenProjectSettings("Project/Scenario Engine");
                ShowNotification(new GUIContent($"{diagnostic.Code}: {diagnostic.Message}"));
                return;
            }

            ScenarioProjectIndexEntry entry = FindDiagnosticScenario(diagnostic, scenarioId);
            if (entry != null)
            {
                GoToDiagnosticInScenario(diagnostic, entry);
                return;
            }

            ShowDiagnosticOutsideScenarioList(diagnostic);
        }

        /// <summary>The listed scenario a problem belongs to: by scenario ID, then its file, then its related file.</summary>
        private ScenarioProjectIndexEntry FindDiagnosticScenario(ScenarioDiagnostic diagnostic, string scenarioId)
        {
            ScenarioProjectIndexEntry entry = null;
            if (!string.IsNullOrEmpty(scenarioId) && _index != null) _index.TryGetEntry(scenarioId, out entry);
            if (entry == null && !string.IsNullOrEmpty(diagnostic.AssetPath))
                entry = FindEntryByAssetPath(diagnostic.AssetPath);
            if (entry == null && !string.IsNullOrEmpty(diagnostic.RelatedAssetPath))
                entry = FindEntryByAssetPath(diagnostic.RelatedAssetPath);
            return entry;
        }

        private void GoToDiagnosticInScenario(ScenarioDiagnostic diagnostic, ScenarioProjectIndexEntry entry)
        {
            bool fromRelated = string.IsNullOrEmpty(diagnostic.AssetPath) &&
                               !string.IsNullOrEmpty(diagnostic.RelatedAssetPath);
            GoToLocation(new ScenarioNavigationLocation(entry.ScenarioId,
                commandIndex: fromRelated ? -1 : diagnostic.CommandIndex,
                line: fromRelated ? diagnostic.RelatedLine : diagnostic.Line,
                column: fromRelated ? 0 : diagnostic.StartColumn,
                assetGuid: FileStore.GetGuid(entry.AssetPath),
                assetPath: entry.AssetPath));
        }

        /// <summary>
        /// A problem with no listed scenario: opens an unlisted .scn read-only, pings another
        /// asset, or explains where the problem is when there is no file to open.
        /// </summary>
        private void ShowDiagnosticOutsideScenarioList(ScenarioDiagnostic diagnostic)
        {
            if (!string.IsNullOrEmpty(diagnostic.AssetPath))
            {
                if (ScenarioImporter.IsTextScenarioPath(diagnostic.AssetPath))
                {
                    OpenTextAssetSafely(diagnostic.AssetPath, diagnostic.Line, diagnostic.StartColumn);
                    return;
                }

                UnityEngine.Object asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(diagnostic.AssetPath);
                if (asset != null)
                {
                    Selection.activeObject = asset;
                    EditorGUIUtility.PingObject(asset);
                    return;
                }

                ShowNotification(new GUIContent(
                    $"{diagnostic.Code}: no file exists at '{diagnostic.AssetPath}'. {diagnostic.Message}"));
                return;
            }

            if (!string.IsNullOrEmpty(diagnostic.RelatedAssetPath))
            {
                ShowNotification(new GUIContent(
                    $"{diagnostic.Code}: {diagnostic.Message} Also at '{diagnostic.RelatedAssetPath}' " +
                    $"line {diagnostic.RelatedLine}."));
                return;
            }

            ShowNotification(new GUIContent($"{diagnostic.Code}: {diagnostic.Message}"));
        }

        /// <summary>
        /// Opens a text scenario that has no index entry without disturbing a dirty buffer.
        /// The open buffer is reused when it already owns this path; anything else is shown
        /// read-only so unsaved work is never redirected.
        /// </summary>
        internal void OpenTextAssetSafely(string assetPath, int line, int column)
        {
            if (_textBuffer != null &&
                string.Equals(_textBuffer.AssetPath, assetPath, StringComparison.Ordinal))
            {
                if (_textEditorWindow == null) OpenTextEditor();
                EditAsText.FocusLine(line, column);
                return;
            }

            TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(assetPath);
            if (asset == null)
            {
                ShowNotification(new GUIContent($"No readable text scenario exists at '{assetPath}'."));
                return;
            }

            ScenarioTextCompareWindow.Open($"Source: {Path.GetFileNameWithoutExtension(assetPath)}",
                "Saved source", asset.text,
                string.Empty, string.Empty,
                string.Empty, string.Empty);
            ShowNotification(new GUIContent(
                "Shown for comparison; your open scenario and edits stay as they are. " +
                "Open the scenario from the tree to edit it."));
        }

        internal void NavigateSearchResult(ScenarioSearchResult result)
        {
            if (result == null) return;
            GoToLocation(new ScenarioNavigationLocation(result.ScenarioId, result.CommandIndex, result.Line,
                result.Column, result.AssetGuid, result.AssetPath));
        }

        private ScenarioProjectIndexEntry FindEntryByAssetPath(string assetPath)
        {
            if (_index == null || string.IsNullOrEmpty(assetPath)) return null;
            for (int entryIndex = 0; entryIndex < _index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = _index.Entries[entryIndex];
                if (string.Equals(entry.AssetPath, assetPath, StringComparison.Ordinal)) return entry;
            }

            return null;
        }

        /// <summary>
        /// Finds the index entry for the open buffer's own asset, matched by GUID first and
        /// by the GUID-resolved path second. A different asset that reused the scenario name
        /// can never match here, so the buffer keeps its identity across project refreshes.
        /// </summary>
        private ScenarioProjectIndexEntry FindEntryForOpenBufferAsset()
        {
            if (_textBuffer == null || string.IsNullOrEmpty(_textBuffer.AssetGuid) || _index == null) return null;
            for (int entryIndex = 0; entryIndex < _index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = _index.Entries[entryIndex];
                if (string.Equals(entry.AssetGuid, _textBuffer.AssetGuid, StringComparison.Ordinal)) return entry;
            }

            // A missing GUID resolves to no path, so a recreated asset at the old path can
            // only be reached here while the buffer's own GUID still resolves to it.
            string currentPath = FileStore.ResolvePath(_textBuffer.AssetGuid);
            return string.IsNullOrEmpty(currentPath) ? null : FindEntryByAssetPath(currentPath);
        }
    }
}