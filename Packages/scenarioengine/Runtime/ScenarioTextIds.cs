using System;
using System.Collections.Generic;
using System.Text;

namespace ScenarioEngine
{
    public static class ScenarioTextIds
    {
        public const string DialogueKind = "Dialogue";
        public const string ChoiceLabelKind = "ChoiceLabel";
        public const string ChoiceReasonKind = "ChoiceReason";
        public const string SpeakerNameKind = "SpeakerName";

        public const string DialogueContentIdPrefix = "~l.";
        public const string ChoiceLabelContentIdPrefix = "~c.";
        public const string ChoiceReasonContentIdPrefix = "~r.";
        public const string SpeakerNameIdPrefix = "~n.";

        private const ulong Fnv1a64OffsetBasis = 14695981039346656037UL;
        private const ulong Fnv1a64Prime = 1099511628211UL;

        public static void Apply(IReadOnlyList<CommandBase> commands)
        {
            if (commands == null) return;
            foreach (CommandBase command in commands)
            {
                if (command is CommandTextDialogue dialogue)
                    dialogue.ContentLineId = CalculateContentId(DialogueContentIdPrefix, dialogue.DialogueLine);
                if (command is not CommandChoice choice || choice.Choices == null) continue;
                foreach (ChoiceEntry option in choice.Choices)
                {
                    if (option == null) continue;
                    option.ContentLabelLineId = CalculateContentId(ChoiceLabelContentIdPrefix, option.Label);
                    option.ContentUnavailableReasonLineId = HasReasonText(option)
                        ? CalculateContentId(ChoiceReasonContentIdPrefix, option.UnavailableReason)
                        : null;
                }
            }
        }

        private static string CalculateContentId(string prefix, string text)
        {
            return prefix + Fnv1a64Hex(TextWithEmptyPlaceholders(text ?? string.Empty));
        }

        private static string TextWithEmptyPlaceholders(string text)
        {
            if (!ScenarioPlaceholderText.ContainsBraces(text)) return text;
            StringBuilder result = new StringBuilder(text.Length);
            for (int index = 0; index < text.Length; index++)
            {
                int braceSpanEnd = ScenarioPlaceholderText.FindBraceSpanEnd(text, index);
                if (braceSpanEnd < 0)
                {
                    result.Append(text[index]);
                    continue;
                }
                bool isEscapedBrace = text[braceSpanEnd] == '{';
                result.Append(isEscapedBrace ? "{{" : "{}");
                index = braceSpanEnd;
            }
            return result.ToString();
        }

        private static string Fnv1a64Hex(string text)
        {
            ulong hash = Fnv1a64OffsetBasis;
            foreach (byte value in Encoding.UTF8.GetBytes(text))
            {
                hash ^= value;
                hash *= Fnv1a64Prime;
            }
            return hash.ToString("x16");
        }

        public static string SpeakerNameId(string characterId) => SpeakerNameIdPrefix + characterId;

        public static bool HasReasonText(ChoiceEntry option) => !string.IsNullOrEmpty(option?.UnavailableReason);

        public static bool Validate(IReadOnlyList<CommandBase> commands, out string error)
        {
            error = null;
            HashSet<string> usedStableIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ScenarioTextId item in GetLocations(commands))
            {
                bool missing = string.IsNullOrWhiteSpace(item.Id);
                bool repeatedStableId = !missing && !string.IsNullOrWhiteSpace(GetStableId(commands, item)) &&
                                        !usedStableIds.Add(item.Kind + ":" + item.Id);
                if (missing || repeatedStableId)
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

    public sealed class ScenarioTextId
    {
        public string Kind;
        public int CommandIndex;
        public int ChoiceIndex = -1;
        public string Id;
    }
}
