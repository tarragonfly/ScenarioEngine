using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    public sealed class ScenarioTreeItem
    {
        public int Id;
        public string Name;
        public string Key;
        public bool IsFolder;
        public ScenarioProjectIndexEntry Entry;
    }

    public static class ScenarioTree
    {
        public static List<TreeViewItemData<ScenarioTreeItem>> Build(IReadOnlyList<ScenarioProjectIndexEntry> entries)
        {
            List<MutableTreeItem> roots = new List<MutableTreeItem>
            {
                new MutableTreeItem("asset", "Asset Scenarios", true),
                new MutableTreeItem("text", "Text Scenarios", true),
            };
            if (entries == null) return Convert(roots);

            for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = entries[entryIndex];
                int rootIndex = entry.SourceKind == ScenarioSourceKind.SoScenario ? 0 : 1;
                string configuredRoot = entry.SourceKind == ScenarioSourceKind.SoScenario
                    ? ScenarioEngineSettings.instance.SoScenariosRootPath
                    : ScenarioEngineSettings.instance.TextScenariosRootPath;
                AddEntry(roots[rootIndex], entry, configuredRoot);
            }

            RemoveEmptyRoots(roots);
            Sort(roots);
            return Convert(roots);
        }

        public static string GetSelectedFolder(ScenarioTreeItem item, ScenarioSourceKind sourceKind)
        {
            string root = sourceKind == ScenarioSourceKind.SoScenario
                ? ScenarioEngineSettings.instance.SoScenariosRootPath
                : ScenarioEngineSettings.instance.TextScenariosRootPath;
            if (item == null) return root;

            if (item.Entry != null && item.Entry.SourceKind == sourceKind)
            {
                string directory = Path.GetDirectoryName(item.Entry.AssetPath)?.Replace('\\', '/');
                return string.IsNullOrWhiteSpace(directory) ? root : directory;
            }

            string prefix = sourceKind == ScenarioSourceKind.SoScenario ? "asset" : "text";
            if (!item.IsFolder || !item.Key.StartsWith(prefix, StringComparison.Ordinal)) return root;
            string relative = item.Key.Length == prefix.Length ? string.Empty : item.Key.Substring(prefix.Length + 1);
            return string.IsNullOrWhiteSpace(relative) ? root : $"{root.TrimEnd('/')}/{relative}";
        }

        private static void AddEntry(MutableTreeItem root, ScenarioProjectIndexEntry entry, string configuredRoot)
        {
            string rootPrefix = configuredRoot.TrimEnd('/') + "/";
            string relative = entry.AssetPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
                ? entry.AssetPath.Substring(rootPrefix.Length)
                : Path.GetFileName(entry.AssetPath);
            string directory = Path.GetDirectoryName(relative)?.Replace('\\', '/');
            MutableTreeItem parent = root;
            if (!string.IsNullOrWhiteSpace(directory))
            {
                string[] segments = directory.Split('/');
                StringBuilder key = new StringBuilder(root.Key);
                for (int segmentIndex = 0; segmentIndex < segments.Length; segmentIndex++)
                {
                    if (string.IsNullOrWhiteSpace(segments[segmentIndex])) continue;
                    key.Append('/').Append(segments[segmentIndex]);
                    parent = GetOrAddFolder(parent, key.ToString(), segments[segmentIndex]);
                }
            }

            parent.Children.Add(new MutableTreeItem($"{root.Key}:scenario:{entry.AssetPath}", entry.ScenarioId, false)
            {
                Entry = entry,
            });
        }

        private static MutableTreeItem GetOrAddFolder(MutableTreeItem parent, string key, string name)
        {
            for (int childIndex = 0; childIndex < parent.Children.Count; childIndex++)
            {
                MutableTreeItem child = parent.Children[childIndex];
                if (child.IsFolder && string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase)) return child;
            }

            MutableTreeItem folder = new MutableTreeItem(key, name, true);
            parent.Children.Add(folder);
            return folder;
        }

        private static void RemoveEmptyRoots(List<MutableTreeItem> roots)
        {
            for (int rootIndex = roots.Count - 1; rootIndex >= 0; rootIndex--)
            {
                if (roots[rootIndex].Children.Count == 0) roots.RemoveAt(rootIndex);
            }
        }

        private static void Sort(List<MutableTreeItem> items)
        {
            items.Sort(static (left, right) =>
            {
                if (left.IsFolder != right.IsFolder) return left.IsFolder ? -1 : 1;
                return string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
            });
            for (int itemIndex = 0; itemIndex < items.Count; itemIndex++) Sort(items[itemIndex].Children);
        }

        private static List<TreeViewItemData<ScenarioTreeItem>> Convert(List<MutableTreeItem> roots)
        {
            HashSet<int> ids = new HashSet<int>();
            List<TreeViewItemData<ScenarioTreeItem>> result = new List<TreeViewItemData<ScenarioTreeItem>>(roots.Count);
            for (int rootIndex = 0; rootIndex < roots.Count; rootIndex++) result.Add(Convert(roots[rootIndex], ids));
            return result;
        }

        private static TreeViewItemData<ScenarioTreeItem> Convert(MutableTreeItem source, HashSet<int> ids)
        {
            int id = GetStableId(source.Key);
            while (!ids.Add(id)) id++;
            ScenarioTreeItem item = new ScenarioTreeItem
            {
                Id = id,
                Name = source.Name,
                Key = source.Key,
                IsFolder = source.IsFolder,
                Entry = source.Entry,
            };
            List<TreeViewItemData<ScenarioTreeItem>> children = new List<TreeViewItemData<ScenarioTreeItem>>(source.Children.Count);
            for (int childIndex = 0; childIndex < source.Children.Count; childIndex++)
                children.Add(Convert(source.Children[childIndex], ids));
            return new TreeViewItemData<ScenarioTreeItem>(id, item, children);
        }

        private static int GetStableId(string value)
        {
            unchecked
            {
                uint hash = 2166136261;
                for (int characterIndex = 0; characterIndex < value.Length; characterIndex++)
                {
                    hash ^= value[characterIndex];
                    hash *= 16777619;
                }

                int id = (int)(hash & 0x7fffffff);
                return id == 0 ? 1 : id;
            }
        }

        private sealed class MutableTreeItem
        {
            public readonly string Key;
            public readonly string Name;
            public readonly bool IsFolder;
            public readonly List<MutableTreeItem> Children = new List<MutableTreeItem>();
            public ScenarioProjectIndexEntry Entry;

            public MutableTreeItem(string key, string name, bool isFolder)
            {
                Key = key;
                Name = name;
                IsFolder = isFolder;
            }
        }
    }
}