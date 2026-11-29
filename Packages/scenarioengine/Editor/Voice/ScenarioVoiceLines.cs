using System;
using System.Collections.Generic;
using System.Text;

namespace ScenarioEngine.Editor
{
    internal enum ScenarioVoicing
    {
        Command,
        Auto,
        Silent,
        NotVoiced,
    }

    internal sealed class ScenarioVoiceLine
    {
        public int CommandIndex;
        public int SourceLine;
        public string SpeakerId;
        public string Text;
        public string Key;
        public ScenarioVoicing Voicing;
        public bool NeedsVoice;
        public bool? HasClip;
        public bool TextChanged;
        public VoiceClipEntry Entry;
        public CommandTextDialogue Command;
        public int VoiceCommandIndex = -1;

        public int LineNumber => ScenarioVoiceKeys.LineNumber(SourceLine, CommandIndex);
    }

    internal sealed class ScenarioKeptVoiceCommand
    {
        public int CommandIndex;
        public int SourceLine;
        public string Key;
        public bool? HasClip;
        public CommandVoice Command;

        public int LineNumber => ScenarioVoiceKeys.LineNumber(SourceLine, CommandIndex);
    }

    internal sealed class ScenarioVoiceScenario
    {
        public string ScenarioId;
        public readonly List<ScenarioVoiceLine> Lines = new List<ScenarioVoiceLine>();
        public readonly List<ScenarioKeptVoiceCommand> KeptVoices = new List<ScenarioKeptVoiceCommand>();
    }

    internal static class ScenarioVoiceLines
    {
        public static ScenarioVoiceScenario Resolve(string scenarioId, IReadOnlyList<CommandBase> commands, ScenarioVoiceFacts voice)
        {
            ScenarioVoiceScenario resolved = new ScenarioVoiceScenario { ScenarioId = scenarioId };
            if (commands == null) return resolved;
            voice ??= ScenarioVoiceFacts.Empty;

            Dictionary<int, int> bindingByLine = FindBindings(commands);
            for (int index = 0; index < commands.Count; index++)
                if (commands[index] is CommandVoice { PlaysKeptVoice: true } kept) resolved.KeptVoices.Add(KeptVoice(kept, index, voice));

            for (int index = 0; index < commands.Count; index++)
            {
                if (commands[index] is not CommandTextDialogue dialogue) continue;
                CommandVoice binding = bindingByLine.TryGetValue(index, out int bindingIndex) ? (CommandVoice)commands[bindingIndex] : null;
                resolved.Lines.Add(ResolveLine(scenarioId, index, dialogue, binding, binding == null ? -1 : bindingIndex, voice));
            }

            MarkChangedText(resolved.Lines);
            return resolved;
        }

        private static Dictionary<int, int> FindBindings(IReadOnlyList<CommandBase> commands)
        {
            Dictionary<int, int> bindingByLine = new Dictionary<int, int>();
            for (int index = 0; index < commands.Count; index++)
            {
                if (commands[index] is not CommandVoice { BindsLine: true }) continue;
                int target = CommandVoice.FindTargetLineIndex(commands, index);
                if (target >= 0) bindingByLine[target] = index;
            }

            return bindingByLine;
        }

        private static ScenarioKeptVoiceCommand KeptVoice(CommandVoice command, int index, ScenarioVoiceFacts voice) => new ScenarioKeptVoiceCommand
        {
            CommandIndex = index,
            SourceLine = command.SourceLine,
            Key = command.Key,
            HasClip = voice.ClipsLoadedByGame ? null : voice.TryFindClip(command.Key, out _),
            Command = command,
        };

        private static ScenarioVoiceLine ResolveLine(string scenarioId, int index, CommandTextDialogue dialogue, CommandVoice binding,
            int bindingIndex, ScenarioVoiceFacts voice)
        {
            ScenarioVoiceLine line = new ScenarioVoiceLine
            {
                CommandIndex = index,
                SourceLine = dialogue.SourceLine,
                SpeakerId = voice.SpeakerId(dialogue.SpeakerId),
                Text = dialogue.DialogueLine ?? string.Empty,
                Command = dialogue,
                VoiceCommandIndex = bindingIndex,
            };
            if (binding != null && binding.IsSilent) line.Voicing = ScenarioVoicing.Silent;
            else if (binding != null)
            {
                line.Voicing = ScenarioVoicing.Command;
                line.Key = binding.Key;
            }
            else if (voice.HasLibrary && voice.AutoVoicing)
            {
                line.Voicing = ScenarioVoicing.Auto;
                line.Key = ScenarioVoiceKeys.ForLine(scenarioId, line.LineNumber);
            }
            else line.Voicing = ScenarioVoicing.NotVoiced;

            line.NeedsVoice = line.Voicing != ScenarioVoicing.Silent && !voice.NeverVoicedSpeakers.Contains(line.SpeakerId ?? string.Empty) &&
                              HasLetterOrDigit(line.Text);
            if (line.Key != null) voice.Entries.TryGetValue(line.Key, out line.Entry);
            line.HasClip = voice.ClipsLoadedByGame ? null : line.Entry != null && line.Entry.Clip != null;
            return line;
        }

        private static void MarkChangedText(List<ScenarioVoiceLine> lines)
        {
            Dictionary<string, bool> anyLineMatches = new Dictionary<string, bool>(ScenarioVoiceKeys.KeyComparer);
            foreach (ScenarioVoiceLine line in lines)
            {
                if (line.Entry == null || string.IsNullOrEmpty(line.Entry.LinkedText)) continue;
                anyLineMatches.TryGetValue(line.Key, out bool matched);
                anyLineMatches[line.Key] = matched || MatchesLinkedLine(line.Entry, line.SpeakerId, line.Text);
            }

            foreach (ScenarioVoiceLine line in lines)
                line.TextChanged = line.Entry != null && !string.IsNullOrEmpty(line.Entry.LinkedText) && !anyLineMatches[line.Key];
        }

        public static bool MatchesLinkedLine(VoiceClipEntry entry, string speakerId, string text)
        {
            if (entry == null || string.IsNullOrEmpty(entry.LinkedText)) return true;
            bool sameSpeaker = string.IsNullOrEmpty(entry.LinkedSpeakerId) ||
                               string.Equals(entry.LinkedSpeakerId, speakerId, StringComparison.OrdinalIgnoreCase);
            return sameSpeaker && string.Equals(NormalizeText(entry.LinkedText), NormalizeText(text), StringComparison.Ordinal);
        }

        public static string NormalizeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            StringBuilder normalized = new StringBuilder(text.Length);
            bool inWhitespace = false;
            foreach (char character in text.Trim())
            {
                if (char.IsWhiteSpace(character))
                {
                    inWhitespace = true;
                    continue;
                }

                if (inWhitespace) normalized.Append(' ');
                inWhitespace = false;
                normalized.Append(character);
            }

            return normalized.ToString();
        }

        private static bool HasLetterOrDigit(string text)
        {
            foreach (char character in text)
                if (char.IsLetterOrDigit(character)) return true;
            return false;
        }
    }
}
