using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    internal enum VoiceKeyAction
    {
        AddVoiceKeys,
        FreezeAutovoiceKeys,
    }

    internal sealed class VoiceKeyInsertion
    {
        public int CommandIndex;
        public int SourceLine;
        public string Key;
        public bool IsFrozenAutovoiceKey;
    }

    internal sealed class VoiceKeyPlan
    {
        public readonly List<VoiceKeyInsertion> Insertions = new List<VoiceKeyInsertion>();
        public readonly List<ScenarioVoiceLine> LinesWithoutSuggestion = new List<ScenarioVoiceLine>();
        public readonly List<ScenarioVoiceLine> LinesMovedOntoAnotherClip = new List<ScenarioVoiceLine>();

        public string Summary(VoiceKeyAction action)
        {
            int frozen = Insertions.Count(insertion => insertion.IsFrozenAutovoiceKey);
            string text = action == VoiceKeyAction.FreezeAutovoiceKeys
                ? $"Write @voice above {frozen} autovoiced lines with clips."
                : $"Write @voice above {Insertions.Count} lines: {Insertions.Count - frozen} suggested keys and {frozen} autovoice keys kept for lines with clips.";
            if (LinesWithoutSuggestion.Count > 0)
                text += $" {LinesWithoutSuggestion.Count} lines get no key, because the scenario ID can't be part of a key: " +
                        string.Join(", ", LinesWithoutSuggestion.Take(5).Select(line => "line " + line.LineNumber)) + ".";
            if (LinesMovedOntoAnotherClip.Count > 0)
                text += $" {LinesMovedOntoAnotherClip.Count} autovoiced lines move onto another clip's key and would play it: " +
                        string.Join(", ", LinesMovedOntoAnotherClip.Take(5).Select(line => "line " + line.LineNumber)) +
                        ". Write @voice none or a key above them afterwards, or use Add @voice keys.";
            return text;
        }
    }

    internal static class ScenarioVoiceKeyWriter
    {
        public static VoiceKeyPlan Plan(VoiceKeyAction action, string scenarioId, IReadOnlyList<CommandBase> commands, ScenarioVoiceFacts voice,
            HashSet<string> takenKeys)
        {
            ScenarioVoiceScenario resolved = ScenarioVoiceLines.Resolve(scenarioId, commands, voice);
            VoiceKeyPlan plan = new VoiceKeyPlan();
            Dictionary<ScenarioVoiceLine, string> suggestions = action == VoiceKeyAction.AddVoiceKeys
                ? VoiceKeySuggestions.Suggest(resolved, takenKeys)
                : new Dictionary<ScenarioVoiceLine, string>();
            foreach (ScenarioVoiceLine line in resolved.Lines)
            {
                if (VoiceKeySuggestions.KeepsAutovoiceKey(line))
                {
                    if (ScenarioVoiceKeys.IsValidKey(line.Key)) plan.Insertions.Add(Insertion(line, line.Key, true));
                    else plan.LinesWithoutSuggestion.Add(line);
                }
                else if (action == VoiceKeyAction.AddVoiceKeys && VoiceKeySuggestions.NeedsSuggestedKey(line))
                {
                    if (suggestions.TryGetValue(line, out string key)) plan.Insertions.Add(Insertion(line, key, false));
                    else plan.LinesWithoutSuggestion.Add(line);
                }
            }

            FindLinesMovedOntoAnotherClip(scenarioId, resolved, voice, plan);
            return plan;
        }

        private static void FindLinesMovedOntoAnotherClip(string scenarioId, ScenarioVoiceScenario resolved, ScenarioVoiceFacts voice, VoiceKeyPlan plan)
        {
            if (plan.Insertions.Count == 0 || voice == null) return;
            HashSet<int> insertedAbove = new HashSet<int>(plan.Insertions.Select(insertion => insertion.CommandIndex));
            foreach (ScenarioVoiceLine line in resolved.Lines)
            {
                if (line.Voicing != ScenarioVoicing.Auto || line.VoiceCommandIndex >= 0 || insertedAbove.Contains(line.CommandIndex)) continue;
                int shift = plan.Insertions.Count(insertion => insertion.CommandIndex < line.CommandIndex);
                if (shift == 0) continue;
                string movedKey = ScenarioVoiceKeys.ForLine(scenarioId, line.LineNumber + shift);
                if (voice.Entries.ContainsKey(movedKey)) plan.LinesMovedOntoAnotherClip.Add(line);
            }
        }

        public static string ApplyToText(string source, VoiceKeyPlan plan)
        {
            List<string> lines = SplitKeepingNewlines(source ?? string.Empty);
            string documentNewline = source != null && source.Contains("\r\n") ? "\r\n" : "\n";
            foreach (VoiceKeyInsertion insertion in plan.Insertions.OrderByDescending(insertion => insertion.SourceLine))
            {
                if (insertion.SourceLine < 1 || insertion.SourceLine > lines.Count)
                    throw new InvalidOperationException($"Line {insertion.SourceLine} is outside the scenario source.");
                string target = lines[insertion.SourceLine - 1];
                string indentation = target.Substring(0, target.Length - target.TrimStart(' ', '\t').Length);
                lines.Insert(insertion.SourceLine - 1, indentation + "@voice " + insertion.Key + documentNewline);
            }

            return string.Concat(lines);
        }

        public static void ApplyToCommands(List<CommandBase> commands, VoiceKeyPlan plan)
        {
            foreach (VoiceKeyInsertion insertion in plan.Insertions.OrderByDescending(insertion => insertion.CommandIndex))
                commands.Insert(insertion.CommandIndex, new CommandVoice { Key = insertion.Key });
        }

        public static bool TryWriteSavedTextScenario(string path, VoiceKeyAction action, ScenarioVoiceFacts voice, HashSet<string> takenKeys,
            Func<VoiceKeyPlan, bool> confirm, out string message)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (ScenarioStableIds.HasOpenTextEdits(guid, path))
            {
                message = $"{Path.GetFileName(path)} has unsaved changes in the Scenario Editor. Save or revert them first.";
                return false;
            }

            string source = File.ReadAllText(path);
            string scenarioId = Path.GetFileNameWithoutExtension(path);
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, scenarioId);
            if (ScenarioDiagnostic.AnyErrors(document.Diagnostics))
            {
                message = $"{Path.GetFileName(path)} has parse errors. Fix them first.";
                return false;
            }

            VoiceKeyPlan plan = Plan(action, scenarioId, document.Commands, voice, takenKeys);
            if (plan.Insertions.Count == 0)
            {
                message = plan.LinesWithoutSuggestion.Count > 0 ? plan.Summary(action) : "No line needs a @voice key.";
                return false;
            }

            if (confirm != null && !confirm(plan))
            {
                message = null;
                return false;
            }

            string revised = ApplyToText(source, plan);
            if (ScenarioDiagnostic.AnyErrors(ScenarioTextParser.ParseDocument(revised, scenarioId).Diagnostics))
            {
                message = $"The @voice lines would make {Path.GetFileName(path)} fail to parse, so nothing was written.";
                return false;
            }

            if (File.ReadAllText(path) != source) throw new IOException("The source changed before the @voice keys could be saved: " + path);
            ScenarioTextFileStore.Current.WriteTextAtomic(path, revised);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            message = plan.Summary(action);
            return true;
        }

        public static bool TryWriteAssetScenario(SoScenario scenario, VoiceKeyAction action, ScenarioVoiceFacts voice, HashSet<string> takenKeys,
            Func<VoiceKeyPlan, bool> confirm, bool saveAsset, out string message)
        {
            VoiceKeyPlan plan = Plan(action, scenario.ScenarioId, scenario.Commands, voice, takenKeys);
            if (plan.Insertions.Count == 0)
            {
                message = plan.LinesWithoutSuggestion.Count > 0 ? plan.Summary(action) : "No line needs a @voice key.";
                return false;
            }

            if (confirm != null && !confirm(plan))
            {
                message = null;
                return false;
            }

            Undo.IncrementCurrentGroup();
            Undo.RecordObject(scenario, action == VoiceKeyAction.AddVoiceKeys ? "Add @voice Keys" : "Freeze Autovoice Keys");
            ApplyToCommands(scenario.Commands, plan);
            EditorUtility.SetDirty(scenario);
            if (saveAsset && EditorUtility.IsPersistent(scenario)) ScenarioTextFileStore.Current.SaveAsset(scenario);
            message = plan.Summary(action);
            return true;
        }

        private static VoiceKeyInsertion Insertion(ScenarioVoiceLine line, string key, bool frozen) => new VoiceKeyInsertion
        {
            CommandIndex = line.CommandIndex,
            SourceLine = line.SourceLine,
            Key = key,
            IsFrozenAutovoiceKey = frozen,
        };

        private static List<string> SplitKeepingNewlines(string source)
        {
            List<string> lines = new List<string>();
            StringBuilder current = new StringBuilder();
            foreach (char character in source)
            {
                current.Append(character);
                if (character != '\n') continue;
                lines.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0) lines.Add(current.ToString());
            return lines;
        }
    }
}
