using System;
using System.Collections.Generic;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    /// <summary>The scenario list on the left: a tree of asset and text scenarios grouped by folder, with problem counts, that opens the clicked scenario.</summary>
    internal sealed class ScenarioTreePane
    {
        private readonly ScenarioEditorWindow _owner;
        private TreeView _scenarioTree;
        private ScenarioTreeItem _selectedTreeItem;
        private bool _updatingScenarioTree;

        internal TreeView Tree => _scenarioTree;
        internal ScenarioTreeItem SelectedItem => _selectedTreeItem;

        internal ScenarioTreePane(ScenarioEditorWindow owner)
        {
            _owner = owner;
        }

        internal TreeView Build()
        {
            _scenarioTree = new TreeView
            {
                makeItem = static () => new Label(),
                selectionType = SelectionType.Single,
            };
            _scenarioTree.bindItem = BindItem;
            _scenarioTree.selectionChanged += HandleSelection;
            _scenarioTree.style.flexGrow = 1f;
            _scenarioTree.style.minHeight = 0f;
            return _scenarioTree;
        }

        /// <summary>Stops listening to the tree; the window calls this when it closes.</summary>
        internal void Detach()
        {
            if (_scenarioTree != null) _scenarioTree.selectionChanged -= HandleSelection;
        }

        internal void Rebuild(IReadOnlyList<ScenarioProjectIndexEntry> entries)
        {
            if (_scenarioTree == null) return;

            List<TreeViewItemData<ScenarioTreeItem>> roots = ScenarioTree.Build(entries);
            _updatingScenarioTree = true;
            try
            {
                _scenarioTree.SetRootItems(roots);
                _scenarioTree.Rebuild();
                _scenarioTree.ExpandAll();
                if (TryFindItem(roots, _owner.SelectedScenarioId, out ScenarioTreeItem selected))
                {
                    _selectedTreeItem = selected;
                    _scenarioTree.SetSelectionById(selected.Id);
                }
                else
                {
                    _selectedTreeItem = null;
                    _scenarioTree.ClearSelection();
                }
            }
            finally
            {
                _updatingScenarioTree = false;
            }
        }

        internal void BindItem(VisualElement element, int index)
        {
            Label label = (Label)element;
            ScenarioTreeItem item = _scenarioTree.GetItemDataForIndex<ScenarioTreeItem>(index);
            label.style.unityTextAlign = TextAnchor.MiddleLeft;
            label.style.unityFontStyleAndWeight = item.Entry != null &&
                                                     string.Equals(item.Entry.ScenarioId, _owner.SelectedScenarioId,
                                                         StringComparison.Ordinal)
                ? FontStyle.Bold
                : FontStyle.Normal;
            if (item.Entry == null)
            {
                label.text = item.Name;
                label.tooltip = item.Key;
                return;
            }

            // The Asset/Text group above each row already says what kind of scenario it is.
            int errors = ScenarioEditorWindow.CountErrors(item.Entry.Diagnostics);
            label.text = errors > 0 ? $"{item.Name}  ({ScenarioEditorWindow.DescribeErrorCount(errors)})" : item.Name;
            label.style.color = errors > 0 ? new StyleColor(ScenarioEditorElements.ErrorTextColor) : new StyleColor(StyleKeyword.Null);
            label.tooltip = ScenarioEditorWindow.ShowTechnicalDetails ? item.Entry.AssetPath : null;
        }

        internal void HandleSelection(IEnumerable<object> selection)
        {
            if (_updatingScenarioTree) return;
            foreach (object value in selection)
            {
                if (value is not ScenarioTreeItem item) continue;
                _selectedTreeItem = item;
                if (item.Entry != null &&
                    !_owner.GoToLocation(ScenarioNavigationLocation.ForCommand(item.Entry.ScenarioId, -1)))
                    _owner.Search.Rebuild(rebuildUnfilteredTree: true);
                return;
            }
        }

        internal static bool TryFindItem(
            IEnumerable<TreeViewItemData<ScenarioTreeItem>> items, string scenarioId,
            out ScenarioTreeItem result)
        {
            foreach (TreeViewItemData<ScenarioTreeItem> item in items)
            {
                if (item.data.Entry != null && string.Equals(item.data.Entry.ScenarioId, scenarioId,
                        StringComparison.Ordinal))
                {
                    result = item.data;
                    return true;
                }

                if (TryFindItem(item.children, scenarioId, out result)) return true;
            }

            result = null;
            return false;
        }
    }
}