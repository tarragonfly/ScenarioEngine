using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using UnityEditor;
using UnityEngine;

using static ScenarioEngine.ScenarioCheck;

namespace ScenarioEngine.Editor
{
    public static class ScenarioProductionExport
    {
        public const string FormatVersion = "7";

        [MenuItem("Tools/Scenario Engine/Export Production Reports")]
        public static void ExportFromMenu()
        {
            string directory = EditorUtility.OpenFolderPanel("Export Production Reports (saved content)", "", "");
            if (string.IsNullOrEmpty(directory)) return;
            if (!TryExport(directory, out string error)) Debug.LogError($"[ScenarioProductionExport] {error}");
            else Debug.Log($"[ScenarioProductionExport] Exported format {FormatVersion} to {directory}.");
        }

        public static void ExportFromCommandLine()
        {
            ScenarioBuildValidator.RunBatchCommand(ExportSavedContentFromArguments);
        }

        private static void ExportSavedContentFromArguments()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, "-scenarioExportPath");
            if (index < 0 || index + 1 >= arguments.Length)
                throw new InvalidOperationException("[ScenarioProductionExport] Supply -scenarioExportPath <directory>.");
            if (!TryExport(arguments[index + 1], out string error))
                throw new InvalidOperationException($"[ScenarioProductionExport] {error}");
        }

        public static bool TryExport(string directory, out string error)
        {
            error = null;
            if (!RequireSavedContent(out error)) return false;
            AssetDatabase.Refresh();
            ScenarioProjectIndex index = ScenarioProjectIndex.Refresh();
            if (!TryGenerate(index, out SortedDictionary<string, string> files, out error)) return false;
            string outputPath = directory;
            try
            {
                directory = Path.GetFullPath(directory);
                string assets = Path.GetFullPath(Application.dataPath);
                if (directory.Equals(assets, StringComparison.OrdinalIgnoreCase) ||
                    directory.StartsWith(assets + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return Fail(out error, "Choose an export folder outside Assets.");
                Directory.CreateDirectory(directory);
                foreach (KeyValuePair<string, string> file in files)
                {
                    outputPath = Path.Combine(directory, file.Key);
                    // Reports are disposable. File.Replace can fail under Unity/Windows when a
                    // reader does not share delete access, even though ordinary overwrite works.
                    File.WriteAllText(outputPath, file.Value, new UTF8Encoding(false));
                }
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                                              exception is ArgumentException)
            {
                error = $"Export failed at '{outputPath}': {exception.Message}. Do not use a partially written report folder.";
                return false;
            }
        }

        internal static bool RequireSavedContent(out string error)
        {
            error = null;
            foreach (ScenarioTextEditBuffer buffer in Resources.FindObjectsOfTypeAll<ScenarioTextEditBuffer>())
            {
                if (buffer.IsDirty || buffer.HasExternalConflict)
                    return Fail(out error, "Save or discard your unsaved scenario changes first. If a file was also edited outside Unity, compare the versions and choose which to keep.");
            }
            foreach (SoScenario scenario in Resources.FindObjectsOfTypeAll<SoScenario>())
            {
                if (EditorUtility.IsPersistent(scenario) && EditorUtility.IsDirty(scenario))
                    return Fail(out error, "Save asset scenario edits first.");
            }
            return true;
        }

        internal static bool TryGenerate(ScenarioProjectIndex index, out SortedDictionary<string, string> files,
            out string error)
        {
            files = null;
            error = null;
            if (index.IsQuickRefresh) return Fail(out error, "Export requires a full saved-project validation, not cached quick checks.");
            foreach (ScenarioDiagnostic diagnostic in index.Diagnostics)
            {
                if (diagnostic.Severity == ScenarioDiagnosticSeverity.Error || diagnostic.Code == "SCN-LINE-ID-MISSING")
                    return Fail(out error, $"Resolve validation before export: {diagnostic}");
            }

            ProductionReports reports = new ProductionReports();
            AppendSpeakerNames(reports.Lines, index.ValidationInputs.Cast);
            List<ScenarioProjectIndexEntry> entries = new List<ScenarioProjectIndexEntry>(index.Entries);
            entries.Sort((left, right) => StringComparer.Ordinal.Compare(left.ScenarioId, right.ScenarioId));
            foreach (ScenarioProjectIndexEntry entry in entries)
            {
                if (!TryAppendScenario(reports, index, entry, out error)) return false;
            }
            AppendVoiceRows(reports.Voice, entries, index.ValidationInputs.Voice);
            files = reports.ToFiles();
            return true;
        }

        /// <summary>The production report files as they are written: the narrative script and each CSV table.</summary>
        private sealed class ProductionReports
        {
            public readonly StringBuilder Script = new StringBuilder("# Narrative script\n\nFormat version: " + FormatVersion +
                "\n\nSaved scenario text in its original language. Step numbers help you find lines; they are not permanent line IDs.\n");
            public readonly StringBuilder Lines = Header("scenario,source_kind,path,command_index,kind,line_id,choice_id,speaker,text,target,condition,unavailable,id_mode");
            public readonly StringBuilder Counts = Header("scenario,dialogue_lines,choice_lines,dialogue_words,choice_words");
            public readonly StringBuilder Characters = Header("scenario,speaker,dialogue_lines,words");
            public readonly StringBuilder Variables = Header("scenario,key,usage,operation,type,declared,command_index,source_line");
            public readonly StringBuilder References = Header("scenario,direction,other_scenario,edge_kind,label,command_index,source_line");
            public readonly StringBuilder Candidates = Header("scenario,path,status,reason");
            public readonly StringBuilder Voice = Header("scenario,path,step,source_line,speaker,voice_key,voicing,status,text,words");

            public SortedDictionary<string, string> ToFiles()
            {
                return new SortedDictionary<string, string>(StringComparer.Ordinal)
                {
                    ["script.md"] = Script.ToString(), ["lines.csv"] = Lines.ToString(),
                    ["counts.csv"] = Counts.ToString(), ["characters.csv"] = Characters.ToString(),
                    ["variables.csv"] = Variables.ToString(), ["references.csv"] = References.ToString(),
                    ["candidates.csv"] = Candidates.ToString(), ["commands.md"] = GenerateCommandReference(),
                    ["voice.csv"] = Voice.ToString(),
                    ["README.md"] = "# Production reports\n\nFormat version: " + FormatVersion +
                        "\n\nSorted by scenario ID (ordinal); script/line rows retain authored command/choice order. No timestamps. UTF-8 without BOM.\n" +
                        "Reference rows sort by source, command, target, edge kind and label. Locations refer to the source of the edge.\n" +
                        "CSV uses quoted fields and LF records. Import columns as text. Command indices are zero-based.\n" +
                        "line_id is never a command index. Rows with the same scenario, kind and Content line_id share one ID. Their texts are the same or differ only inside {...}.\n" +
                        "id_mode is Content for IDs calculated from the text and Stable for explicit permanent IDs. A Content ID hashes the text with each {...} placeholder as {}, without the speaker, so it changes when that text changes.\n" +
                        "SpeakerName rows come first in lines.csv, one per character, with the display name as text. Their line_id is ~n. and the character ID. scenario and command_index are empty, and id_mode is Stable.\n" +
                        "Counts use whitespace-delimited source tokens, including markup; not locale-aware linguistic counts.\n" +
                        "characters.csv gives speaker usage/counts by scenario. Choice labels have no speaker. Reasons are not counted as dialogue.\n" +
                        "Candidates only have no incoming scenario edges; external entry points are not modeled.\n" +
                        "voice.csv has one row per dialogue line and per kept voice, sorted by speaker, scenario ID and step. voicing is command (@voice key), auto (autovoicing key), silent (@voice none), kept (@voice keep:true) or not voiced. status is has clip, no clip, new line (needs voice and has no key), text changed (the clip was linked for other text or another speaker), not needed (silent, a never-voiced speaker, or no letters or digits) or game loader (clips come from the game's loader).\n" +
                        "Translation: ScenarioRunner.FindTranslatedText gets the scenario, line_id and text columns of a lines.csv row and returns the translated text. Stable IDs repeat in other scenarios, so key a table on scenario and line_id. There is no import of translated files.\n" +
                        "Reports are disposable; authoritative content remains .scn and SoScenario assets.\n"
                };
            }
        }

        /// <summary>One scenario's dialogue/choice line and word totals, with per-speaker usage (counts.csv and characters.csv).</summary>
        private sealed class ScenarioTally
        {
            public int DialogueLines;
            public int ChoiceLines;
            public int DialogueWords;
            public int ChoiceWords;
            public readonly SortedDictionary<string, int[]> SpeakerUsage = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
        }

        private static void AppendSpeakerNames(StringBuilder lines, ScenarioCastFacts cast)
        {
            foreach (KeyValuePair<string, string> character in cast.DisplayNames)
                Row(lines, "", "", "", "", ScenarioTextIds.SpeakerNameKind, ScenarioTextIds.SpeakerNameId(character.Key), "",
                    character.Key, character.Value, "", "", "", "Stable");
        }

        private static bool TryAppendScenario(ProductionReports reports, ScenarioProjectIndex index,
            ScenarioProjectIndexEntry entry, out string error)
        {
            ScenarioTextIds.Apply(entry.Commands);
            if (!ScenarioTextIds.Validate(entry.Commands, out error)) return false;
            ScenarioTally tally = new ScenarioTally();
            reports.Script.Append("\n## ").Append(Markdown(entry.ScenarioId)).Append("\n\nSource: ")
                .Append(entry.SourceKind).Append("; ").Append(Markdown(entry.AssetPath)).Append("\n");
            for (int commandIndex = 0; commandIndex < entry.Commands.Count; commandIndex++)
            {
                CommandBase command = entry.Commands[commandIndex];
                if (command is CommandTextDialogue dialogue)
                {
                    if (!TryAppendDialogue(reports, entry, dialogue, commandIndex, tally, out error)) return false;
                }
                else if (command is CommandChoice choice)
                    AppendChoices(reports, entry, choice, commandIndex, tally);
                else
                    AppendCommandSummary(reports.Script, command, commandIndex);
            }
            Row(reports.Counts, entry.ScenarioId, tally.DialogueLines, tally.ChoiceLines, tally.DialogueWords, tally.ChoiceWords);
            foreach (KeyValuePair<string, int[]> speaker in tally.SpeakerUsage)
                Row(reports.Characters, entry.ScenarioId, speaker.Key, speaker.Value[0], speaker.Value[1]);
            AppendVariableRows(reports.Variables, index, entry);
            AppendReferenceRows(reports, index, entry);
            return true;
        }

        private static bool TryAppendDialogue(ProductionReports reports, ScenarioProjectIndexEntry entry,
            CommandTextDialogue dialogue, int commandIndex, ScenarioTally tally, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(dialogue.LineId))
                return Fail(out error, $"{entry.ScenarioId}: could not calculate the dialogue ID.");
            int words = CountWords(dialogue.DialogueLine);
            tally.DialogueLines++;
            tally.DialogueWords += words;
            string speaker = dialogue.SpeakerId ?? string.Empty;
            if (!tally.SpeakerUsage.TryGetValue(speaker, out int[] usage))
            {
                usage = new int[2];
                tally.SpeakerUsage.Add(speaker, usage);
            }
            usage[0]++;
            usage[1] += words;
            Row(reports.Lines, entry.ScenarioId, entry.SourceKind, entry.AssetPath, commandIndex, ScenarioTextIds.DialogueKind,
                dialogue.LineId, "", speaker, dialogue.DialogueLine, "", "", "", IdMode(dialogue.StableLineId));
            reports.Script.Append("\n- [").Append(Markdown(dialogue.LineId)).Append("] **")
                .Append(Markdown(speaker)).Append("**: ").Append(Markdown(dialogue.DialogueLine)).Append('\n');
            return true;
        }

        private static void AppendChoices(ProductionReports reports, ScenarioProjectIndexEntry entry,
            CommandChoice choice, int commandIndex, ScenarioTally tally)
        {
            foreach (ChoiceEntry option in choice.Choices)
            {
                tally.ChoiceLines++;
                tally.ChoiceWords += CountWords(option.Label);
                AppendChoice(reports, entry, option, commandIndex);
            }
        }

        private static void AppendChoice(ProductionReports reports, ScenarioProjectIndexEntry entry,
            ChoiceEntry option, int commandIndex)
        {
            string condition = FormatCondition(option.AvailabilityCondition);
            string choiceId = option.ChoiceId ?? string.Empty;
            bool hasReason = ScenarioTextIds.HasReasonText(option);
            // One row per translatable text: the label, then the unavailable reason when it has text.
            Row(reports.Lines, entry.ScenarioId, entry.SourceKind, entry.AssetPath, commandIndex, ScenarioTextIds.ChoiceLabelKind,
                option.LabelLineId, choiceId, "", option.Label, option.ResolvedTargetId, condition,
                option.UnavailableBehavior, IdMode(option.StableLabelLineId));
            if (hasReason)
                Row(reports.Lines, entry.ScenarioId, entry.SourceKind, entry.AssetPath, commandIndex, ScenarioTextIds.ChoiceReasonKind,
                    option.UnavailableReasonLineId, choiceId, "", option.UnavailableReason, option.ResolvedTargetId,
                    condition, option.UnavailableBehavior, IdMode(option.StableUnavailableReasonLineId));
            reports.Script.Append("\n- Choice ");
            if (choiceId.Length > 0) reports.Script.Append(Markdown(choiceId)).Append(' ');
            reports.Script.Append('[').Append(Markdown(option.LabelLineId)).Append("]: ")
                .Append(Markdown(option.Label)).Append(" -> ").Append(Markdown(option.ResolvedTargetId))
                .Append("; condition: ").Append(Markdown(condition)).Append("; unavailable: ")
                .Append(option.UnavailableBehavior).Append("; reason: ");
            if (hasReason) reports.Script.Append('[').Append(Markdown(option.UnavailableReasonLineId)).Append("] ");
            reports.Script.Append(Markdown(option.UnavailableReason));
            if (option.Assignments != null && option.Assignments.Count > 0)
                reports.Script.Append("; sets: ").Append(Markdown(VariableAssignment.Format(option.Assignments)));
            reports.Script.Append('\n');
        }

        private static void AppendCommandSummary(StringBuilder script, CommandBase command, int commandIndex)
        {
            // Keep flow/state context in the review script, including asset-only commands.
            string description = ScenarioCommandTextFormatter.TryFormat(command, out string text)
                ? text : command?.ToString();
            script.Append("\n- Command ").Append(Number(commandIndex)).Append(": ")
                .Append(Markdown(description)).Append('\n');
        }

        private static void AppendVariableRows(StringBuilder variables, ScenarioProjectIndex index,
            ScenarioProjectIndexEntry entry)
        {
            foreach (ScenarioVariableUsage usage in entry.VariableUsages)
            {
                bool isPreset = index.ValidationInputs.Variables.ContainsKey(usage.Key);
                VariableType? type = index.ValidationInputs.GetVariableType(usage.Key);
                string declared;
                if (isPreset) declared = "Preset";
                else if (type != null) declared = "Inferred";
                else declared = "";
                Row(variables, entry.ScenarioId, usage.Key, usage.Kind, OperationName(usage),
                    type?.ToString() ?? "Unknown", declared,
                    usage.Range.CommandIndex, usage.Range.StartLine);
            }
        }

        private static void AppendReferenceRows(ProductionReports reports, ScenarioProjectIndex index,
            ScenarioProjectIndexEntry entry)
        {
            List<ScenarioReference> outgoing = SortedReferences(index.GetOutgoing(entry.ScenarioId));
            List<ScenarioReference> incoming = SortedReferences(index.GetIncoming(entry.ScenarioId));
            foreach (ScenarioReference reference in outgoing) ReferenceRow(reports.References, entry.ScenarioId, "Outgoing", reference.TargetId, reference);
            foreach (ScenarioReference reference in incoming) ReferenceRow(reports.References, entry.ScenarioId, "Incoming", reference.SourceId, reference);
            if (incoming.Count == 0)
                Row(reports.Candidates, entry.ScenarioId, entry.AssetPath, "Unreferenced candidate",
                    "No incoming scenario edges. May be a game/debug entry point; not a proven unreachable error.");
        }

        public static string GenerateCommandReference()
        {
            ScenarioCommandAutoRegister.RegisterKeywordsFromAllAssemblies();
            List<ScenarioTextCommandDescriptor> descriptors = new List<ScenarioTextCommandDescriptor>(ScenarioTextParser.CommandDescriptors);
            descriptors.Sort((left, right) => StringComparer.Ordinal.Compare(left.Keyword, right.Keyword));
            StringBuilder text = new StringBuilder("# Scenario command reference\n\nFormat version: " + FormatVersion +
                "\n\nGenerated from ScenarioTextParser.CommandDescriptors. Named arguments are recommended.\n" +
                "Positions are zero-based; -1 means named-only. Required means grammar-required; project validation may impose additional rules.\n" +
                "Legacy SPEAKER: prose remains accepted without an ID; prepare IDs before production export.\n" +
                "@set has no named arguments: the rest of the line is a ';'-separated list such as HasMap=true; Gold-=10. " +
                "Choice set: uses the same list. Values may be calculations such as Gold - Price * 2 (functions: abs, min, max, clamp, random).\n" +
                "if: takes an expression that gives true or false, such as Gold >= 10 && !HasMap; it replaces condition: and logic:.\n");
            foreach (ScenarioTextCommandDescriptor descriptor in descriptors)
            {
                text.Append("\n## @").Append(descriptor.Keyword).Append("\n\nAliases: ")
                    .Append(Markdown(string.Join(", ", descriptor.Aliases))).Append("\n\n")
                    .Append("| Argument | Position | Required | Default | Type | Values / aliases |\n")
                    .Append("|---|---|---|---|---|---|\n");
                foreach (ScenarioEngine.ScenarioTextArgumentDescriptor argument in descriptor.Arguments)
                    text.Append("| ").Append(Markdown(argument.Name)).Append(" | ").Append(Number(argument.Position))
                        .Append(" | ").Append(argument.Required ? "yes" : "no").Append(" | ").Append(Markdown(argument.DefaultValue))
                        .Append(" | ").Append(argument.ValueType).Append(" | ")
                        .Append(Markdown(string.Join(", ", argument.EnumValues))).Append(" / ")
                        .Append(Markdown(string.Join(", ", argument.Aliases))).Append(" |\n");
                text.Append("\nExtra named arguments: ").Append(descriptor.AllowExtraNamedArguments ? "yes" : "no")
                    .Append(". Extra positional arguments: ").Append(descriptor.AllowExtraPositionalArguments ? "yes" : "no").Append(".\n");
            }
            return text.ToString();
        }

        private static List<ScenarioReference> SortedReferences(IReadOnlyList<ScenarioReference> source)
        {
            List<ScenarioReference> result = new List<ScenarioReference>(source);
            result.Sort((left, right) =>
            {
                int comparison = StringComparer.Ordinal.Compare(left.SourceId, right.SourceId);
                if (comparison != 0) return comparison;
                comparison = (left.Location?.CommandIndex ?? -1).CompareTo(right.Location?.CommandIndex ?? -1);
                if (comparison != 0) return comparison;
                comparison = StringComparer.Ordinal.Compare(left.TargetId, right.TargetId);
                if (comparison != 0) return comparison;
                comparison = StringComparer.Ordinal.Compare(left.EdgeKind, right.EdgeKind);
                return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(left.Label, right.Label);
            });
            return result;
        }

        private static void ReferenceRow(StringBuilder text, string scenario, string direction, string other, ScenarioReference reference)
        {
            Row(text, scenario, direction, other, reference.EdgeKind, reference.Label,
                reference.Location?.CommandIndex ?? -1, reference.Location?.Line ?? 0);
        }

        private static string FormatCondition(ConditionGroup group)
        {
            if (group != null && group.UsesExpression) return "If(" + group.Expression.Trim() + ")";
            if (group?.Conditions == null || group.Conditions.Count == 0) return "Always";
            List<string> conditions = new List<string>();
            foreach (ScenarioCondition condition in group.Conditions)
                conditions.Add($"{condition.VariableKey}:{condition.Operator}:{condition.CompareValue}");
            return group.Mode + "(" + string.Join("; ", conditions) + ")";
        }

        private static string OperationName(ScenarioVariableUsage usage)
        {
            if (usage.Kind == ScenarioVariableUsageKind.Read) return "read";
            switch (usage.Operation)
            {
                case VariableAssignmentOperation.AssignIfUnset: return "assign_if_unset";
                case VariableAssignmentOperation.Add: return "add";
                case VariableAssignmentOperation.Subtract: return "subtract";
                default: return "assign";
            }
        }

        private sealed class VoiceRow
        {
            public string Speaker;
            public string ScenarioId;
            public int Step;
            public object[] Values;
        }

        private static void AppendVoiceRows(StringBuilder voiceCsv, List<ScenarioProjectIndexEntry> entries, ScenarioVoiceFacts voice)
        {
            List<VoiceRow> rows = new List<VoiceRow>();
            foreach (ScenarioProjectIndexEntry entry in entries)
            {
                ScenarioVoiceScenario resolved = ScenarioVoiceLines.Resolve(entry.ScenarioId, entry.Commands, voice);
                foreach (ScenarioVoiceLine line in resolved.Lines)
                    rows.Add(new VoiceRow
                    {
                        Speaker = line.SpeakerId ?? string.Empty, ScenarioId = entry.ScenarioId, Step = line.CommandIndex,
                        Values = new object[]
                        {
                            entry.ScenarioId, entry.AssetPath, line.CommandIndex, SourceLineText(line.SourceLine), line.SpeakerId,
                            line.Key, VoicingName(line.Voicing), VoiceStatus(line, voice), line.Text, CountWords(line.Text),
                        },
                    });
                foreach (ScenarioKeptVoiceCommand kept in resolved.KeptVoices)
                    rows.Add(new VoiceRow
                    {
                        Speaker = string.Empty, ScenarioId = entry.ScenarioId, Step = kept.CommandIndex,
                        Values = new object[]
                        {
                            entry.ScenarioId, entry.AssetPath, kept.CommandIndex, SourceLineText(kept.SourceLine), string.Empty,
                            kept.Key, "kept", ClipStatus(kept.HasClip), string.Empty, 0,
                        },
                    });
            }

            rows.Sort((left, right) =>
            {
                int comparison = string.CompareOrdinal(left.Speaker, right.Speaker);
                if (comparison == 0) comparison = string.CompareOrdinal(left.ScenarioId, right.ScenarioId);
                return comparison != 0 ? comparison : left.Step.CompareTo(right.Step);
            });
            foreach (VoiceRow row in rows) Row(voiceCsv, row.Values);
        }

        internal static string VoicingName(ScenarioVoicing voicing) => voicing switch
        {
            ScenarioVoicing.Command => "command",
            ScenarioVoicing.Auto => "auto",
            ScenarioVoicing.Silent => "silent",
            _ => "not voiced",
        };

        internal static string VoiceStatus(ScenarioVoiceLine line, ScenarioVoiceFacts voice)
        {
            if (!line.NeedsVoice) return "not needed";
            if (line.Key == null) return "new line";
            if (line.TextChanged) return "text changed";
            return voice.ClipsLoadedByGame ? "game loader" : ClipStatus(line.HasClip);
        }

        private static string ClipStatus(bool? hasClip) => hasClip switch
        {
            null => "game loader",
            true => "has clip",
            false => "no clip",
        };

        private static string SourceLineText(int sourceLine) => sourceLine > 0 ? Number(sourceLine) : string.Empty;

        private static int CountWords(string text)
        {
            int count = 0;
            bool inWord = false;
            foreach (char character in text ?? string.Empty)
            {
                if (char.IsWhiteSpace(character)) inWord = false;
                else if (!inWord) { count++; inWord = true; }
            }
            return count;
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static StringBuilder Header(string columns) => new StringBuilder("format_version," + columns + "\n");

        private static string IdMode(string stableLineId) => string.IsNullOrWhiteSpace(stableLineId) ? "Content" : "Stable";

        private static void Row(StringBuilder text, params object[] values)
        {
            text.Append('"').Append(FormatVersion).Append('"');
            foreach (object value in values)
                text.Append(",\"").Append((Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).Replace("\"", "\"\""))
                    .Append('"');
            text.Append('\n');
        }

        private static string Markdown(string value)
        {
            return (value ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                .Replace("\\", "\\\\").Replace("|", "&#124;").Replace("*", "\\*").Replace("_", "\\_")
                .Replace("[", "\\[").Replace("]", "\\]").Replace("`", "\\`").Replace("~", "\\~")
                .Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "<br>");
        }
    }
}