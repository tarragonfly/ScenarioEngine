using System;
using System.Collections.Generic;
using System.IO;

using ScenarioEngine.Inspector;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    public static class ScenarioDebugSettings
    {
        private const string KeyPrefix = "ScenarioDebug.";

        private static string s_enabledKey;
        private static string s_entryScenarioIdKey;

        private static string EnabledKey => s_enabledKey ??= ProjectEditorPrefs.Key(KeyPrefix, "IsEnabled");

        private static string EntryScenarioIdKey =>
            s_entryScenarioIdKey ??= ProjectEditorPrefs.Key(KeyPrefix, "EntryScenarioId");

        public static bool IsEnabled
        {
            get => EditorPrefs.GetBool(EnabledKey, false);
            set => EditorPrefs.SetBool(EnabledKey, value);
        }

        public static string EntryScenarioId
        {
            get => EditorPrefs.GetString(EntryScenarioIdKey, string.Empty);
            set => EditorPrefs.SetString(EntryScenarioIdKey, value);
        }

        public static List<string> GetAllScenarioIds()
        {
            List<string> ids = new List<string>();
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                if (entry.SourceKind == ScenarioSourceKind.SoScenario) ids.Add(entry.ScenarioId);
            }

            ids.Sort();
            return ids;
        }

        public static List<ScenarioEntry> GetAllScenarioEntries()
        {
            string rootPrefix = ScenarioEngineSettings.instance.SoScenariosRootPath.TrimEnd('/') + "/";
            List<ScenarioEntry> entries = new List<ScenarioEntry>();
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                if (entry.SourceKind != ScenarioSourceKind.SoScenario) continue;
                string menuPath;
                if (entry.AssetPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string relative = entry.AssetPath.Substring(rootPrefix.Length);
                    string subFolder = Path.GetDirectoryName(relative)?.Replace('\\', '/');
                    menuPath = string.IsNullOrEmpty(subFolder)
                        ? entry.ScenarioId
                        : $"{subFolder}/{entry.ScenarioId}";
                }
                else
                {
                    menuPath = entry.ScenarioId;
                }

                entries.Add(new ScenarioEntry {Id = entry.ScenarioId, MenuPath = menuPath});
            }

            entries.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
            return entries;
        }

        public static List<ScenarioEntry> GetAllTextScenarioEntries()
        {
            string rootPath = ScenarioEngineSettings.instance.TextScenariosRootPath.TrimEnd('/');
            string rootPrefix = rootPath + "/";
            List<ScenarioEntry> entries = new List<ScenarioEntry>();
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                if (entry.SourceKind != ScenarioSourceKind.TextScenario) continue;
                string menuPath;
                if (entry.AssetPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    string relative = entry.AssetPath.Substring(rootPrefix.Length);
                    string subFolder = Path.GetDirectoryName(relative)?.Replace('\\', '/');
                    string localPath = string.IsNullOrEmpty(subFolder) ? entry.ScenarioId : $"{subFolder}/{entry.ScenarioId}";
                    menuPath = $"Text Scenarios/{localPath}";
                }
                else
                {
                    menuPath = $"Text Scenarios/{entry.ScenarioId}";
                }

                entries.Add(new ScenarioEntry {Id = entry.ScenarioId, MenuPath = menuPath});
            }

            entries.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
            return entries;
        }

        public static List<ScenarioEntry> GetAllEntriesCombined()
        {
            List<ScenarioEntry> all = new List<ScenarioEntry>();
            foreach (ScenarioEntry e in GetAllScenarioEntries())
                all.Add(new ScenarioEntry {Id = e.Id, MenuPath = $"SoScenarios/{e.MenuPath}"});
            all.AddRange(GetAllTextScenarioEntries());
            return all;
        }

        public static List<DropdownChoice> BuildSoScenarioChoices(string excludeId = null)
        {
            List<DropdownChoice> choices = new List<DropdownChoice>();
            foreach (ScenarioEntry entry in GetAllScenarioEntries())
            {
                if (entry.Id == excludeId) continue;
                choices.Add(new DropdownChoice(entry.MenuPath, entry.Id));
            }

            return choices;
        }

        public static List<DropdownChoice> BuildTextScenarioChoices(string excludeId = null)
        {
            List<DropdownChoice> choices = new List<DropdownChoice>();
            List<ScenarioEntry> entries = GetAllTextScenarioEntries();
            for (int entryIndex = 0; entryIndex < entries.Count; entryIndex++)
            {
                ScenarioEntry entry = entries[entryIndex];
                if (entry.Id == excludeId) continue;
                choices.Add(new DropdownChoice(entry.MenuPath.Replace("Text Scenarios/", string.Empty), entry.Id));
            }

            return choices;
        }

        public static List<DropdownChoice> BuildBlackboardKeyChoices()
        {
            List<DropdownChoice> choices = new List<DropdownChoice>();
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            foreach (KeyValuePair<string, BlackboardPresetEntry> pair in index.VariableSchema)
            {
                BlackboardPresetEntry entry = pair.Value;
                string label = string.IsNullOrWhiteSpace(entry.Description)
                    ? entry.Key
                    : $"{entry.Key} -- {entry.Description}";
                string menuPath = string.IsNullOrWhiteSpace(entry.Category) ? label : $"{entry.Category}/{label}";
                choices.Add(new DropdownChoice(menuPath, entry.Key));
            }

            foreach (KeyValuePair<string, VariableType> pair in index.ValidationInputs.InferredVariables)
            {
                if (index.VariableSchema.ContainsKey(pair.Key)) continue;
                choices.Add(new DropdownChoice($"From scripts/{pair.Key} ({pair.Value})", pair.Key));
            }

            return choices;
        }

        public static HashSet<string> ScanTextScenarioKeys()
        {
            HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                if (entry.SourceKind != ScenarioSourceKind.TextScenario) continue;
                for (int usageIndex = 0; usageIndex < entry.VariableUsages.Count; usageIndex++)
                {
                    string key = entry.VariableUsages[usageIndex].Key;
                    if (!string.IsNullOrWhiteSpace(key)) keys.Add(key);
                }
            }

            return keys;
        }

        public static List<BlackboardKeyInfo> BuildBlackboardKeyRegistry()
        {
            Dictionary<string, BlackboardKeyInfo> registry = new Dictionary<string, BlackboardKeyInfo>(StringComparer.Ordinal);
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            string schemaPath = ScenarioEngineSettings.instance.BlackboardPresetPath;
            foreach (KeyValuePair<string, BlackboardPresetEntry> pair in index.VariableSchema)
            {
                BlackboardPresetEntry entry = pair.Value;
                registry.Add(entry.Key, new BlackboardKeyInfo
                {
                    Key = entry.Key,
                    Type = entry.Type.ToString().ToLowerInvariant(),
                    DefaultValue = entry.Value,
                    Category = entry.Category,
                    Description = entry.Description,
                });
                registry[entry.Key].Sources.Add(new BlackboardKeySource
                {
                    Label = Path.GetFileNameWithoutExtension(schemaPath),
                    AssetPath = schemaPath,
                    SourceKind = BlackboardKeySource.Kind.Preset,
                });
            }

            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry scenario = index.Entries[entryIndex];
                for (int usageIndex = 0; usageIndex < scenario.VariableUsages.Count; usageIndex++)
                {
                    ScenarioVariableUsage usage = scenario.VariableUsages[usageIndex];
                    if (!registry.TryGetValue(usage.Key, out BlackboardKeyInfo info))
                    {
                        info = new BlackboardKeyInfo {Key = usage.Key};
                        registry.Add(usage.Key, info);
                    }

                    if (string.IsNullOrEmpty(info.Type) && index.ValidationInputs.InferredVariables.TryGetValue(usage.Key, out VariableType inferredType))
                        info.Type = inferredType.ToString().ToLowerInvariant();
                    info.Sources.Add(new BlackboardKeySource
                    {
                        Label = scenario.ScenarioId,
                        AssetPath = scenario.AssetPath,
                        SourceKind = scenario.SourceKind == ScenarioSourceKind.SoScenario
                            ? BlackboardKeySource.Kind.SoScenario
                            : BlackboardKeySource.Kind.TextScenario,
                    });
                }
            }

            List<BlackboardKeyInfo> result = new List<BlackboardKeyInfo>(registry.Values);
            result.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        public class BlackboardKeyInfo
        {
            public string Key;
            public string Type;
            public string DefaultValue;
            public string Category;
            public string Description;
            public readonly List<BlackboardKeySource> Sources = new List<BlackboardKeySource>();
        }

        public class BlackboardKeySource
        {
            public enum Kind
            {
                Preset,
                SoScenario,
                TextScenario
            }

            public string Label;
            public string AssetPath;
            public Kind SourceKind;
        }

        public struct ScenarioEntry
        {
            public string Id;
            public string MenuPath;
        }
    }
}