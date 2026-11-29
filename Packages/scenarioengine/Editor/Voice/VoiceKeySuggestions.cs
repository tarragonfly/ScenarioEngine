using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ScenarioEngine.Editor
{
    internal static class VoiceKeySuggestions
    {
        private const int MaxLetterSuffixes = 26;

        public static HashSet<string> CollectTakenKeys(IEnumerable<IReadOnlyList<CommandBase>> scenarios, ScenarioVoiceFacts voice)
        {
            HashSet<string> taken = new HashSet<string>(ScenarioVoiceKeys.KeyComparer);
            foreach (IReadOnlyList<CommandBase> commands in scenarios)
            {
                if (commands == null) continue;
                foreach (CommandBase command in commands)
                    if (command is CommandVoice voiceCommand && !string.IsNullOrEmpty(voiceCommand.Key)) taken.Add(voiceCommand.Key);
            }

            if (voice == null) return taken;
            foreach (VoiceClipEntry entry in voice.AllEntries)
                if (!string.IsNullOrEmpty(entry.Key)) taken.Add(entry.Key);
            foreach (VoiceFolderClip clip in voice.FolderClips) taken.Add(clip.FileName);
            return taken;
        }

        public static bool KeepsAutovoiceKey(ScenarioVoiceLine line) =>
            line.VoiceCommandIndex < 0 && line.Voicing == ScenarioVoicing.Auto && line.HasClip != false;

        public static bool NeedsSuggestedKey(ScenarioVoiceLine line) =>
            line.NeedsVoice && line.VoiceCommandIndex < 0 && (line.Voicing == ScenarioVoicing.NotVoiced || line.HasClip == false);

        public static Dictionary<ScenarioVoiceLine, string> Suggest(ScenarioVoiceScenario scenario, HashSet<string> takenKeys)
        {
            Dictionary<ScenarioVoiceLine, string> suggestions = new Dictionary<ScenarioVoiceLine, string>();
            List<(int Index, string Key)> keysInOrder = new List<(int, string)>();
            Dictionary<string, int> highestNumberByPrefix = new Dictionary<string, int>(ScenarioVoiceKeys.KeyComparer);
            foreach (ScenarioVoiceLine line in scenario.Lines)
                if (line.VoiceCommandIndex >= 0 && line.Key != null) keysInOrder.Add((line.CommandIndex, line.Key));

            foreach (ScenarioVoiceLine line in scenario.Lines)
            {
                if (!NeedsSuggestedKey(line)) continue;
                string prefix = scenario.ScenarioId + line.SpeakerId;
                if (!ScenarioVoiceKeys.IsValidKey(prefix + "1")) continue;
                string key = SuggestKey(prefix, line.CommandIndex, keysInOrder, takenKeys, highestNumberByPrefix);
                if (key == null) continue;
                suggestions[line] = key;
                takenKeys.Add(key);
                keysInOrder.Add((line.CommandIndex, key));
                if (highestNumberByPrefix.TryGetValue(prefix, out int highest) && TryReadNumber(prefix, key, out int number))
                    highestNumberByPrefix[prefix] = Math.Max(highest, number);
            }

            return suggestions;
        }

        private static string SuggestKey(string prefix, int lineIndex, List<(int Index, string Key)> keysInOrder, HashSet<string> takenKeys,
            Dictionary<string, int> highestNumberByPrefix)
        {
            int above = -1;
            int below = -1;
            int aboveIndex = int.MinValue;
            int belowIndex = int.MaxValue;
            foreach ((int index, string key) in keysInOrder)
            {
                if (!TryReadNumber(prefix, key, out int number)) continue;
                if (index < lineIndex && index > aboveIndex)
                {
                    aboveIndex = index;
                    above = number;
                }
                else if (index > lineIndex && index < belowIndex)
                {
                    belowIndex = index;
                    below = number;
                }
            }

            if (above >= 0) return FirstFree(prefix, above + 1, above, takenKeys);
            if (below > 1) return FirstFree(prefix, below - 1, below - 1, takenKeys);
            int start = below == 1 ? HighestNumber(prefix, takenKeys, highestNumberByPrefix) + 1 : 1;
            for (int number = Math.Max(start, 1); number < int.MaxValue; number++)
                if (!takenKeys.Contains(prefix + Number(number))) return prefix + Number(number);
            return null;
        }

        private static int HighestNumber(string prefix, HashSet<string> takenKeys, Dictionary<string, int> highestNumberByPrefix)
        {
            if (highestNumberByPrefix.TryGetValue(prefix, out int highest)) return highest;
            highest = 0;
            foreach (string key in takenKeys)
                if (TryReadNumber(prefix, key, out int number)) highest = Math.Max(highest, number);
            highestNumberByPrefix[prefix] = highest;
            return highest;
        }

        private static string FirstFree(string prefix, int preferred, int letterBase, HashSet<string> takenKeys)
        {
            if (preferred >= 1 && !takenKeys.Contains(prefix + Number(preferred))) return prefix + Number(preferred);
            for (int letter = 0; letter < MaxLetterSuffixes; letter++)
            {
                string key = prefix + Number(Math.Max(letterBase, 0)) + (char)('a' + letter);
                if (!takenKeys.Contains(key)) return key;
            }

            return null;
        }

        private static bool TryReadNumber(string prefix, string key, out int number)
        {
            number = 0;
            if (key == null || key.Length <= prefix.Length || !key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            int end = prefix.Length;
            while (end < key.Length && char.IsDigit(key[end])) end++;
            if (end == prefix.Length) return false;
            for (int index = end; index < key.Length; index++)
                if (key[index] < 'a' || key[index] > 'z') return false;
            return int.TryParse(key.Substring(prefix.Length, end - prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out number);
        }

        private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
    }
}
