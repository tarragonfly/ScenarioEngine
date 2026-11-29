using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace ScenarioEngine.Editor
{
    public enum ScenarioStableIdAction { RepairDuplicates, Add, Remove }

    /// <summary>Writes optional stable IDs into authored source, never into a separate identity history.</summary>
    public static class ScenarioStableIds
    {
        [MenuItem("Tools/Scenario Engine/Add Stable IDs")]
        public static void AddFromMenu() => ChangeSavedFromMenu(ScenarioStableIdAction.Add);

        [MenuItem("Tools/Scenario Engine/Remove Stable IDs")]
        public static void RemoveFromMenu() => ChangeSavedFromMenu(ScenarioStableIdAction.Remove);

        private static void ChangeSavedFromMenu(ScenarioStableIdAction action)
        {
            if (!ScenarioProductionExport.RequireSavedContent(out string error))
            {
                Debug.LogError("[ScenarioStableIds] " + error);
                return;
            }
            try
            {
                int count = ChangeSaved(action);
                Debug.Log($"[ScenarioStableIds] Stable ID update completed ({count} changes). Source files and asset scenarios contain the permanent values.");
            }
            catch (Exception exception) { Debug.LogError("[ScenarioStableIds] " + exception.Message); }
        }

        public static int ChangeIds(IReadOnlyList<CommandBase> commands, ScenarioStableIdAction action, string assetGuid)
        {
            ScenarioTextIds.Apply(commands);
            List<ScenarioTextId> items = ScenarioTextIds.GetLocations(commands);
            Dictionary<string, int> counts = CountIdOccurrences(items);
            int needed = CountStableIdsToAssign(commands, items, counts, action);
            long lastId = ScenarioTextIdAllocations.Current.Reserve(assetGuid, commands, needed);
            int changed = CloneSharedTextEntries(commands);
            foreach (ScenarioTextId item in items)
            {
                string stable = ScenarioTextIds.GetStableId(commands, item);
                bool hasStable = !string.IsNullOrWhiteSpace(stable);
                if (action == ScenarioStableIdAction.Remove)
                {
                    if (!hasStable) continue;
                    ScenarioTextIds.SetStableId(commands, item, null);
                    changed++;
                    continue;
                }
                bool duplicate = hasStable && counts[item.Kind + ":" + item.Id] > 1;
                if (!duplicate && (hasStable || action != ScenarioStableIdAction.Add)) continue;
                ScenarioTextIds.SetStableId(commands, item, (++lastId).ToString(CultureInfo.InvariantCulture));
                changed++;
            }
            ScenarioTextIds.Apply(commands);
            return changed;
        }

        private static Dictionary<string, int> CountIdOccurrences(List<ScenarioTextId> items)
        {
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (ScenarioTextId item in items)
            {
                string key = item.Kind + ":" + item.Id;
                counts.TryGetValue(key, out int count);
                counts[key] = count + 1;
            }
            return counts;
        }

        private static int CountStableIdsToAssign(IReadOnlyList<CommandBase> commands, List<ScenarioTextId> items,
            Dictionary<string, int> counts, ScenarioStableIdAction action)
        {
            int needed = 0;
            foreach (ScenarioTextId item in items)
            {
                bool hasStable = !string.IsNullOrWhiteSpace(ScenarioTextIds.GetStableId(commands, item));
                if (action != ScenarioStableIdAction.Remove &&
                    ((hasStable && counts[item.Kind + ":" + item.Id] > 1) || (!hasStable && action == ScenarioStableIdAction.Add)))
                    needed++;
            }
            return needed;
        }

        private static int CloneSharedTextEntries(IReadOnlyList<CommandBase> commands)
        {
            if (commands == null) return 0;
            int changed = 0;
            HashSet<CommandBase> seenCommands = new HashSet<CommandBase>();
            HashSet<List<ChoiceEntry>> seenLists = new HashSet<List<ChoiceEntry>>();
            HashSet<ChoiceEntry> seenOptions = new HashSet<ChoiceEntry>();
            for (int index = 0; index < commands.Count; index++)
            {
                CommandBase command = commands[index];
                if (command is not CommandTextDialogue && command is not CommandChoice) continue;
                // Unity's SerializeReference array duplication can reuse the same command object.
                // Separate its storage before assigning occurrence-specific IDs.
                if (!seenCommands.Add(command))
                {
                    command = CloneRepeatedCommand(commands, index);
                    changed++;
                }
                if (command is CommandChoice choice)
                    changed += CloneSharedChoiceEntries(choice, seenLists, seenOptions);
            }
            return changed;
        }

        private static CommandBase CloneRepeatedCommand(IReadOnlyList<CommandBase> commands, int index)
        {
            if (commands is not IList<CommandBase> editable)
                throw new InvalidOperationException("Copied narrative commands require an editable command list.");
            CommandBase copy = (CommandBase)JsonUtility.FromJson(JsonUtility.ToJson(commands[index]), commands[index].GetType());
            editable[index] = copy;
            return copy;
        }

        private static int CloneSharedChoiceEntries(CommandChoice choice, HashSet<List<ChoiceEntry>> seenLists, HashSet<ChoiceEntry> seenOptions)
        {
            if (choice.Choices == null) return 0;
            int changed = 0;
            if (!seenLists.Add(choice.Choices))
            {
                choice.Choices = new List<ChoiceEntry>(choice.Choices);
                changed++;
            }
            for (int option = 0; option < choice.Choices.Count; option++)
            {
                ChoiceEntry entry = choice.Choices[option];
                if (entry == null || seenOptions.Add(entry)) continue;
                choice.Choices[option] = JsonUtility.FromJson<ChoiceEntry>(JsonUtility.ToJson(entry));
                changed++;
            }
            return changed;
        }

        public static string Rewrite(string source, string scenarioId, ScenarioStableIdAction action, out int count, string assetGuid)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, scenarioId);
            count = 0;
            if (ScenarioDiagnostic.AnyErrors(document.Diagnostics)) return source;
            count = ChangeIds(document.Commands, action, assetGuid);
            return count == 0 ? source : WriteIds(source, scenarioId, document.Commands);
        }

        internal static string WriteIds(string source, string scenarioId, IReadOnlyList<CommandBase> commands)
        {
            ScenarioTextDocument original = ScenarioTextParser.ParseDocument(source, scenarioId);
            HashSet<int> changed = FindCommandsWithChangedStableIds(original, commands);
            string revised = ReplaceCommandsWithChangedIds(source, scenarioId, commands, changed);
            ScenarioTextDocument result = ScenarioTextParser.ParseDocument(revised, scenarioId);
            RequireUnchangedAuthoredContent(original, result);
            return revised;
        }

        private static HashSet<int> FindCommandsWithChangedStableIds(ScenarioTextDocument original, IReadOnlyList<CommandBase> commands)
        {
            List<ScenarioTextId> before = ScenarioTextIds.GetLocations(original.Commands);
            List<ScenarioTextId> after = ScenarioTextIds.GetLocations(commands);
            if (original.Commands.Count != commands.Count || before.Count != after.Count)
                throw new InvalidOperationException("The command list changed while writing stable IDs.");
            HashSet<int> changed = new HashSet<int>();
            for (int index = 0; index < before.Count; index++)
            {
                if (before[index].Kind != after[index].Kind || before[index].CommandIndex != after[index].CommandIndex ||
                    before[index].ChoiceIndex != after[index].ChoiceIndex)
                    throw new InvalidOperationException("The text locations changed while writing stable IDs.");
                if (ScenarioTextIds.GetStableId(original.Commands, before[index]) != ScenarioTextIds.GetStableId(commands, after[index]))
                    changed.Add(after[index].CommandIndex);
            }
            return changed;
        }

        private static string ReplaceCommandsWithChangedIds(string source, string scenarioId,
            IReadOnlyList<CommandBase> commands, HashSet<int> changed)
        {
            string revised = source;
            for (int index = commands.Count - 1; index >= 0; index--)
            {
                if (!changed.Contains(index)) continue;
                if (!ScenarioCommandTextFormatter.TryFormat(commands[index], out string text) ||
                    !ScenarioTextDocumentEditor.TryReplaceCommand(ScenarioTextParser.ParseDocument(revised, scenarioId), index, text, out revised))
                    throw new InvalidOperationException("Could not write stable IDs without losing source content.");
            }
            return revised;
        }

        private static void RequireUnchangedAuthoredContent(ScenarioTextDocument original, ScenarioTextDocument result)
        {
            if (result.Commands.Count != original.Commands.Count)
                throw new InvalidOperationException("Writing stable IDs changed the command count.");
            if (ScenarioDiagnostic.AnyErrors(result.Diagnostics))
                throw new InvalidOperationException("Writing stable IDs produced invalid source.");
            foreach (ScenarioTextId item in ScenarioTextIds.GetLocations(original.Commands))
                ScenarioTextIds.SetStableId(original.Commands, item, null);
            foreach (ScenarioTextId item in ScenarioTextIds.GetLocations(result.Commands))
                ScenarioTextIds.SetStableId(result.Commands, item, null);
            ScenarioTextIds.Apply(original.Commands);
            ScenarioTextIds.Apply(result.Commands);
            for (int index = 0; index < original.Commands.Count; index++)
                if (JsonUtility.ToJson(original.Commands[index]) != JsonUtility.ToJson(result.Commands[index]))
                    throw new InvalidOperationException("Writing stable IDs changed authored content.");
        }

        internal static bool RepairAsset(SoScenario scenario)
        {
            if (scenario == null || scenario.Commands == null) return false;
            Undo.RecordObject(scenario, "Repair copied stable IDs");
            int changed = ChangeIds(scenario.Commands, ScenarioStableIdAction.RepairDuplicates,
                AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(scenario)));
            if (changed == 0) return false;
            EditorUtility.SetDirty(scenario);
            return true;
        }

        internal static int ChangeSaved(ScenarioStableIdAction action, IEnumerable<string> paths = null)
        {
            if (File.Exists(ScenarioRename.RecoveryPath)) return 0;
            if (paths == null) paths = FindSavedScenarioPaths();
            int count = 0;
            foreach (string path in paths)
            {
                if (ScenarioImporter.IsTextScenarioPath(path) && File.Exists(path))
                    count += UpdateStableIdsInTextScenario(path, action);
                else if (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                    count += UpdateStableIdsInAssetScenario(path, action);
            }
            if (count > 0) ScenarioProjectIndex.Invalidate();
            return count;
        }

        private static List<string> FindSavedScenarioPaths()
        {
            List<string> found = new List<string>();
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            if (AssetDatabase.IsValidFolder(settings.TextScenariosRootPath))
                foreach (string guid in AssetDatabase.FindAssets("t:TextAsset", new[] { settings.TextScenariosRootPath }))
                    found.Add(AssetDatabase.GUIDToAssetPath(guid));
            if (AssetDatabase.IsValidFolder(settings.SoScenariosRootPath))
                foreach (string guid in AssetDatabase.FindAssets("t:SoScenario", new[] { settings.SoScenariosRootPath }))
                    found.Add(AssetDatabase.GUIDToAssetPath(guid));
            return found;
        }

        private static int UpdateStableIdsInTextScenario(string path, ScenarioStableIdAction action)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (HasOpenTextEdits(guid, path)) return 0;
            string source = File.ReadAllText(path);
            string revised = Rewrite(source, Path.GetFileNameWithoutExtension(path), action, out int changed, guid);
            if (revised == source)
            {
                TextAsset imported = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                if (imported == null || imported.text != source) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                return 0;
            }
            if (File.ReadAllText(path) != source || AssetDatabase.AssetPathToGUID(path) != guid)
                throw new IOException("The source changed before stable IDs could be saved: " + path);
            ScenarioTextFileStore.Current.WriteTextAtomic(path, revised);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return changed;
        }

        internal static bool HasOpenTextEdits(string assetGuid, string path)
        {
            bool openEdits = false;
            foreach (ScenarioTextEditBuffer buffer in Resources.FindObjectsOfTypeAll<ScenarioTextEditBuffer>())
            {
                if (buffer.AssetGuid != assetGuid) continue;
                if (buffer.HasPendingSourceImport) throw new IOException("Source import must complete before use: " + path);
                if (buffer.IsDirty || buffer.HasExternalConflict) openEdits = true;
            }
            return openEdits;
        }

        private static int UpdateStableIdsInAssetScenario(string path, ScenarioStableIdAction action)
        {
            SoScenario scenario = AssetDatabase.LoadAssetAtPath<SoScenario>(path);
            if (scenario == null || EditorUtility.IsDirty(scenario)) return 0;
            Undo.RecordObject(scenario, "Update stable IDs");
            int changed = ChangeIds(scenario.Commands, action, AssetDatabase.AssetPathToGUID(path));
            if (changed == 0) return 0;
            EditorUtility.SetDirty(scenario);
            ScenarioTextFileStore.Current.SaveAsset(scenario);
            return changed;
        }

        internal static string RepairSaved(IEnumerable<string> paths = null)
        {
            try { ChangeSaved(ScenarioStableIdAction.RepairDuplicates, paths); return null; }
            catch (Exception exception) { return exception.Message; }
        }
    }

    internal sealed class ScenarioStableIdSaveProcessor : AssetModificationProcessor
    {
        private static string[] OnWillSaveAssets(string[] paths)
        {
            List<string> allowed = new List<string>();
            foreach (string path in paths)
            {
                try
                {
                    if (path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                        ScenarioStableIds.RepairAsset(AssetDatabase.LoadAssetAtPath<SoScenario>(path));
                    allowed.Add(path);
                }
                catch (Exception exception) { Debug.LogError("[ScenarioStableIds] " + path + ": " + exception.Message); }
            }
            return allowed.ToArray();
        }
    }
}