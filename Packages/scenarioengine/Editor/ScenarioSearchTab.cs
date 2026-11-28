using System;
using System.Collections.Generic;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>The Search tab: searches as you type, narrows the scenario tree to the matches and lists each match to jump to.</summary>
    internal sealed class ScenarioSearchTab
    {
        private readonly ScenarioEditorWindow _owner;
        private const int SearchDebounceMs = 250;
        private ScrollView _searchResultList;
        private IVisualElementScheduledItem _searchScheduled;

        internal ScrollView ResultList => _searchResultList;

        internal ScenarioSearchTab(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        internal ScrollView BuildResultList()
        {
            _searchResultList = ScenarioEditorElements.CreateTabScrollList();
            return _searchResultList;
        }

        /// <summary>
        /// Debounces both tree filtering and result generation so a keystroke triggers one
        /// combined refresh instead of two separate scans.
        /// </summary>
        internal void Schedule()
        {
            _searchScheduled = ScenarioEditorElements.Debounce(_owner.rootVisualElement, _searchScheduled,
                () => Rebuild(rebuildUnfilteredTree: true), SearchDebounceMs);
        }

        internal void Rebuild(bool rebuildUnfilteredTree = false)
        {
            _owner.ParsePendingText();
            string query = _owner.SearchQuery?.Trim() ?? string.Empty;
            if (query.Length == 0)
            {
                if (rebuildUnfilteredTree) _owner.TreePane.Rebuild(_owner.Index?.Entries);
                _searchResultList?.Clear();
                _searchResultList?.Add(ScenarioEditorElements.CreateHintLabel("Type in the search box above to find dialogue, choices, characters and more."));
                return;
            }

            List<ScenarioSearchResult> results = ScenarioSearch.Search(query, _owner.Index, _owner.TextBuffer, out bool truncated);
            HashSet<string> matchingAssetPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (ScenarioSearchResult result in results) matchingAssetPaths.Add(result.AssetPath);
            _owner.TreePane.Rebuild(_owner.Index?.Entries.FindAll(entry => matchingAssetPaths.Contains(entry.AssetPath)));
            if (_searchResultList == null) return;
            _searchResultList.Clear();
            for (int resultIndex = 0; resultIndex < results.Count; resultIndex++)
            {
                ScenarioSearchResult result = results[resultIndex];
                ScenarioSearchResult captured = result;
                Button button = ScenarioEditorElements.CreateListRowButton(string.Empty, () => _owner.NavigateSearchResult(captured));
                button.AddToClassList("scenario-editor__search-result");
                button.tooltip = FormatSearchResult(result);
                Label where = new Label(DescribeSearchLocation(result));
                where.AddToClassList("scenario-editor__search-where");
                button.Add(where);
                Label excerpt = new Label(result.Excerpt);
                excerpt.AddToClassList("scenario-editor__search-excerpt");
                button.Add(excerpt);
                _searchResultList.Add(button);
            }

            if (results.Count == 0) _searchResultList.Add(ScenarioEditorElements.CreateHintLabel("No matches."));
            else if (truncated)
                _searchResultList.Add(ScenarioEditorElements.CreateHintLabel(
                    $"Showing the first {ScenarioSearch.DefaultMaxResults} matches. Type more words to narrow the search."));
        }

        internal static string DescribeSearchLocation(ScenarioSearchResult result)
        {
            string location = result.ScenarioId;
            if (result.CommandIndex >= 0) location += $", step {result.CommandIndex + 1}";
            else if (result.Line > 0) location += $", line {result.Line}";
            location += $" - {DescribeSearchMatch(result.MatchKind)}";
            if (result.FromWorkingBuffer && result.WorkingBufferIsDirty) location += " (unsaved changes)";
            if (ScenarioEditorWindow.ShowTechnicalDetails && !string.IsNullOrEmpty(result.AssetPath)) location += $"  [{result.AssetPath}]";
            return location;
        }

        internal static string DescribeSearchMatch(ScenarioSearchMatchKind kind)
        {
            switch (kind)
            {
                case ScenarioSearchMatchKind.ScenarioId: return "scenario name";
                case ScenarioSearchMatchKind.AssetPath: return "file location";
                case ScenarioSearchMatchKind.Dialogue: return "dialogue";
                case ScenarioSearchMatchKind.ChoiceLabel: return "choice text";
                case ScenarioSearchMatchKind.Comment: return "comment";
                case ScenarioSearchMatchKind.CommandKeyword: return "step type";
                case ScenarioSearchMatchKind.CommandValue: return "step setting";
                case ScenarioSearchMatchKind.VariableKey: return "variable";
                case ScenarioSearchMatchKind.ConditionKey: return "condition";
                case ScenarioSearchMatchKind.SpeakerId:
                case ScenarioSearchMatchKind.SpeakerName: return "speaker";
                case ScenarioSearchMatchKind.TargetId: return "link";
                case ScenarioSearchMatchKind.LineId: return "line ID";
                case ScenarioSearchMatchKind.ChoiceId: return "choice ID";
                default: return kind.ToString();
            }
        }

        /// <summary>Full match details for tooltips and bug reports.</summary>
        internal static string FormatSearchResult(ScenarioSearchResult result)
        {
            string source;
            if (result.FromWorkingBuffer)
                source = result.WorkingBufferIsDirty ? "Your unsaved changes" : "Saved text";
            else
                source = result.SourceKind == ScenarioSourceKind.TextScenario ? "Text Asset" : "Asset Scenario";
            string location;
            if (result.Line > 0 && result.Column > 0) location = $"L{result.Line}:C{result.Column}";
            else if (result.Line > 0) location = $"L{result.Line}";
            else if (result.CommandIndex >= 0) location = $"#{result.CommandIndex}";
            else location = "-";
            string path = string.IsNullOrEmpty(result.AssetPath) ? "-" : result.AssetPath;
            return $"[{source}] {result.ScenarioId} {path} {location} {result.MatchKind}: {result.Excerpt}";
        }
    }
}