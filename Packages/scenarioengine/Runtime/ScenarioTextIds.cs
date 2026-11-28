using System;
using System.Collections.Generic;
using System.Globalization;

namespace ScenarioEngine
{
    /// <summary>
    /// Calculates occurrence-specific localization line IDs without modifying authored stable IDs.
    /// Gameplay choice IDs (<see cref="ChoiceEntry.ChoiceId"/>) are authored and are not line IDs.
    /// </summary>
    public static class ScenarioTextIds
    {
        public const string DialogueKind = "Dialogue";
        public const string ChoiceLabelKind = "ChoiceLabel";
        public const string ChoiceReasonKind = "ChoiceReason";

        public static void Apply(IReadOnlyList<CommandBase> commands)
        {
            if (commands == null) return;
            Dictionary<string, int> occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (CommandBase command in commands)
            {
                if (command is CommandTextDialogue dialogue)
                    dialogue.ContentLineId = CalculateOccurrenceId("auto_line_", dialogue.SpeakerId, dialogue.DialogueLine, occurrences);
                if (command is not CommandChoice choice || choice.Choices == null) continue;
                foreach (ChoiceEntry option in choice.Choices)
                {
                    if (option == null) continue;
                    option.ContentLabelLineId = CalculateOccurrenceId("auto_choice_label_", option.Label, null, occurrences);
                    option.ContentUnavailableReasonLineId = HasReasonText(option)
                        ? CalculateOccurrenceId("auto_choice_reason_", option.UnavailableReason, null, occurrences)
                        : null;
                }
            }
        }

        private static string CalculateOccurrenceId(string prefix, string first, string second, Dictionary<string, int> occurrences)
        {
            first ??= string.Empty;
            second ??= string.Empty;
            string id = prefix + ScenarioContentHash.Calculate(first.Length.ToString(CultureInfo.InvariantCulture) + ":" + first + second);
            occurrences.TryGetValue(id, out int count);
            occurrences[id] = ++count;
            return count == 1 ? id : id + "_" + count.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>A reason line exists only when there is reason text to translate.</summary>
        public static bool HasReasonText(ChoiceEntry option) => !string.IsNullOrEmpty(option?.UnavailableReason);

        public static bool Validate(IReadOnlyList<CommandBase> commands, out string error)
        {
            error = null;
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ScenarioTextId item in GetLocations(commands))
            {
                if (string.IsNullOrWhiteSpace(item.Id) || !used.Add(item.Kind + ":" + item.Id))
                {
                    error = "A narrative ID is missing or duplicated. The saved source must finish automatic ID repair before use.";
                    return false;
                }
            }
            return true;
        }

        public static List<ScenarioTextId> GetLocations(IReadOnlyList<CommandBase> commands)
        {
            List<ScenarioTextId> result = new List<ScenarioTextId>();
            if (commands == null) return result;
            for (int index = 0; index < commands.Count; index++)
            {
                if (commands[index] is CommandTextDialogue dialogue)
                    result.Add(new ScenarioTextId { Kind = DialogueKind, CommandIndex = index, Id = dialogue.LineId });
                if (commands[index] is not CommandChoice choice || choice.Choices == null) continue;
                for (int option = 0; option < choice.Choices.Count; option++)
                {
                    ChoiceEntry entry = choice.Choices[option];
                    result.Add(new ScenarioTextId { Kind = ChoiceLabelKind, CommandIndex = index, ChoiceIndex = option, Id = entry?.LabelLineId });
                    if (HasReasonText(entry))
                        result.Add(new ScenarioTextId { Kind = ChoiceReasonKind, CommandIndex = index, ChoiceIndex = option, Id = entry.UnavailableReasonLineId });
                }
            }
            return result;
        }

        public static string GetStableId(IReadOnlyList<CommandBase> commands, ScenarioTextId item)
        {
            if (item.Kind == DialogueKind) return ((CommandTextDialogue)commands[item.CommandIndex]).StableLineId;
            ChoiceEntry option = ((CommandChoice)commands[item.CommandIndex]).Choices[item.ChoiceIndex];
            return item.Kind == ChoiceReasonKind ? option?.StableUnavailableReasonLineId : option?.StableLabelLineId;
        }

        public static void SetStableId(IReadOnlyList<CommandBase> commands, ScenarioTextId item, string id)
        {
            if (item.Kind == DialogueKind)
            {
                ((CommandTextDialogue)commands[item.CommandIndex]).StableLineId = id;
                return;
            }
            if (((CommandChoice)commands[item.CommandIndex]).Choices[item.ChoiceIndex] is not ChoiceEntry option) return;
            if (item.Kind == ChoiceReasonKind) option.StableUnavailableReasonLineId = id;
            else option.StableLabelLineId = id;
        }
    }

    /// <summary>A localization line ID and its location in the current parsed scenario.</summary>
    public sealed class ScenarioTextId
    {
        public string Kind;
        public int CommandIndex;
        public int ChoiceIndex = -1;
        public string Id;
    }
}