using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ScenarioEngine.Editor
{
    internal sealed class ScenarioVoiceProjectScenario
    {
        public string ScenarioId;
        public string AssetPath;
        public IReadOnlyList<CommandBase> Commands;
        public bool IsText;
    }

    internal static class ScenarioVoiceValidator
    {
        private static readonly string InvalidKeyRule =
            $"Voice keys use only {ScenarioVoiceKeys.AllowedCharacters}, and '{ScenarioVoiceKeys.SilentKey}' and '{ScenarioVoiceKeys.StopKey}' are reserved.";

        public static void ValidateScenario(ScenarioValidationPass pass, IReadOnlyList<CommandBase> commands, Func<int, int> lineOf)
        {
            ScenarioVoiceFacts voice = pass.Voice;
            if (voice == null || !voice.HasLibrary || commands == null) return;

            List<ScenarioVoiceLine> lines = ScenarioVoiceLines.Resolve(pass.ScenarioId, commands, voice).Lines;
            bool usesAutovoiceKeys = lines.Exists(line => line.Voicing == ScenarioVoicing.Auto);
            if (usesAutovoiceKeys && !ScenarioVoiceKeys.IsValidKey(ScenarioVoiceKeys.ForLine(pass.ScenarioId, 1)))
                pass.Result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, "SCN-VOICE-SCENARIO-NAME",
                    $"Autovoicing keys lines by scenario ID, and '{pass.ScenarioId}' can't be part of a voice key. {InvalidKeyRule} Rename the scenario, or write @voice before its lines.",
                    pass.AssetPath, 0, -1));

            Dictionary<int, int> boundLines = new Dictionary<int, int>();
            for (int index = 0; index < commands.Count; index++)
            {
                if (commands[index] is not CommandVoice command) continue;
                pass.Line = lineOf(index);
                pass.Index = index;
                ValidateVoiceCommand(pass, voice, commands, command, index, boundLines);
            }

            foreach (ScenarioVoiceLine line in lines)
            {
                if (!line.TextChanged) continue;
                Warn(pass, lineOf(line.CommandIndex), line.CommandIndex, "SCN-VOICE-TEXT-CHANGED",
                    $"Clip '{line.Key}' was recorded for {line.Entry.LinkedSpeakerId}: \"{line.Entry.LinkedText}\", and this line is now {line.SpeakerId}: \"{line.Text}\". Re-record it, or use Remember current text in the Voice Over window.");
            }
        }

        private static void ValidateVoiceCommand(ScenarioValidationPass pass, ScenarioVoiceFacts voice, IReadOnlyList<CommandBase> commands,
            CommandVoice command, int index, Dictionary<int, int> boundLines)
        {
            bool playsKey = !command.IsStop && !command.IsSilent;
            if (playsKey && !ScenarioVoiceKeys.IsValidKey(command.Key))
                pass.Report("SCN-VOICE-KEY-INVALID", $"@voice key '{command.Key}' is not a valid voice key. {InvalidKeyRule}");
            else if (playsKey && !voice.ClipsLoadedByGame && !voice.Entries.ContainsKey(command.Key))
                Warn(pass, "SCN-VOICE-KEY-UNKNOWN", $"The voice library has no clip for '{command.Key}'. Deliver '{command.Key}.wav' to the voice folder and rebuild the library, or link a clip in the Voice Over window.");

            if ((command.IsSilent || command.IsStop) && (command.Keep || command.Loop))
                Warn(pass, "SCN-VOICE-FORM", $"keep and loop do nothing on '@voice {command.Key}'.");
            else if (command.Loop && !command.Keep)
                Warn(pass, "SCN-VOICE-FORM", "loop:true needs keep:true. A line's voice doesn't loop.");

            if (playsKey && (command.Volume < 0f || command.Volume > 1f))
                Warn(pass, "SCN-VOICE-VOLUME", $"volume:{command.Volume.ToString(CultureInfo.InvariantCulture)} is outside 0 to 1, and plays as {Math.Clamp(command.Volume, 0f, 1f).ToString(CultureInfo.InvariantCulture)}.");

            if (command.BindsLine) ValidateBinding(pass, commands, index, boundLines);
        }

        private static void ValidateBinding(ScenarioValidationPass pass, IReadOnlyList<CommandBase> commands, int index, Dictionary<int, int> boundLines)
        {
            int target = CommandVoice.FindTargetLineIndex(commands, index);
            if (target < 0)
            {
                Warn(pass, "SCN-VOICE-NO-LINE", "This @voice has no dialogue line after it before a choice, go-to, branch, nest command or the end of the scenario, so it voices nothing.");
                return;
            }

            if (boundLines.TryGetValue(target, out int earlier))
                Warn(pass, "SCN-VOICE-STACKED", $"Step {earlier + 1} already has a @voice for the same line. This later one wins; remove one of them.");
            boundLines[target] = index;
        }

        public static void ValidateProject(ScenarioValidationResult result, ScenarioVoiceFacts voice, IReadOnlyList<ScenarioVoiceProjectScenario> scenarios)
        {
            if (voice == null || !voice.HasLibrary) return;
            List<ScenarioDiagnostic> diagnostics = result.Diagnostics;
            string libraryPath = voice.LibraryPath;

            foreach (VoiceClipEntry entry in voice.AllEntries)
            {
                if (ScenarioVoiceKeys.IsReserved(entry.Key))
                    diagnostics.Add(Error("SCN-VOICE-RESERVED-KEY", $"Library key '{entry.Key}' is reserved by @voice. Rename the clip.", libraryPath));
                else if (!ScenarioVoiceKeys.IsValidKey(entry.Key))
                    diagnostics.Add(Error("SCN-VOICE-KEY-INVALID", $"Library key '{entry.Key}' is not a valid voice key. {InvalidKeyRule}", libraryPath));
            }

            foreach (ScenarioVoiceFacts.DuplicateKey duplicate in voice.DuplicateEntryKeys)
                diagnostics.Add(Error("SCN-VOICE-DUPLICATE-KEY",
                    $"The voice library lists key '{duplicate.Key}' more than once: {string.Join(", ", duplicate.Paths)}.", libraryPath));
            foreach (ScenarioVoiceFacts.DuplicateKey duplicate in voice.DuplicateClipNames)
                diagnostics.Add(Error("SCN-VOICE-DUPLICATE-KEY",
                    $"Clips under the voice folder share the file name '{duplicate.Key}', so their key isn't unique: {string.Join(", ", duplicate.Paths)}. Rename all but one.", libraryPath));

            if (voice.ClipsLoadedByGame) return;
            if (voice.ClipsNotStreaming.Count > 0)
                diagnostics.Add(Warning("SCN-VOICE-LOAD-TYPE",
                    $"{voice.ClipsNotStreaming.Count} voice clips don't use the Streaming load type, for example {string.Join(", ", voice.ClipsNotStreaming.Take(3))}. Use Streaming load type in the Voice Over window's Coverage tab.", libraryPath));

            if (voice.AutoVoicing) ValidateAutovoiceKeys(diagnostics, voice, scenarios);
        }

        private static void ValidateAutovoiceKeys(List<ScenarioDiagnostic> diagnostics, ScenarioVoiceFacts voice,
            IReadOnlyList<ScenarioVoiceProjectScenario> scenarios)
        {
            HashSet<string> commandKeys = new HashSet<string>(scenarios.SelectMany(scenario => scenario.Commands ?? Array.Empty<CommandBase>())
                .OfType<CommandVoice>().Where(command => !string.IsNullOrEmpty(command.Key)).Select(command => command.Key), ScenarioVoiceKeys.KeyComparer);
            Dictionary<string, ScenarioVoiceProjectScenario> byId = new Dictionary<string, ScenarioVoiceProjectScenario>(StringComparer.OrdinalIgnoreCase);
            foreach (ScenarioVoiceProjectScenario scenario in scenarios) byId.TryAdd(scenario.ScenarioId, scenario);

            foreach (string key in voice.Entries.Keys)
            {
                if (commandKeys.Contains(key) || !ScenarioVoiceKeys.TryParseLineKey(key, out string scenarioId, out int number)) continue;
                if (!ScenarioVoiceKeys.KeyComparer.Equals(key, ScenarioVoiceKeys.ForLine(scenarioId, number)))
                {
                    diagnostics.Add(Warning("SCN-VOICE-LINE-NUMBER",
                        $"Clip '{key}' never plays: autovoicing builds '{ScenarioVoiceKeys.ForLine(scenarioId, number)}' for line {number} of '{scenarioId}'. Rename the clip without leading zeros.", voice.LibraryPath));
                    continue;
                }

                if (!byId.TryGetValue(scenarioId, out ScenarioVoiceProjectScenario scenario))
                {
                    diagnostics.Add(Warning("SCN-VOICE-SCENARIO-UNKNOWN",
                        $"Clip '{key}' reads as line {number} of scenario '{scenarioId}', and no scenario has that ID. Rename the clip, or write @voice {key} before its line.", voice.LibraryPath));
                    continue;
                }

                if (FindDialogueAtLineNumber(scenario.Commands, number) == null) diagnostics.Add(LineNumberWarning(key, scenario, number));
            }
        }

        private static ScenarioDiagnostic LineNumberWarning(string key, ScenarioVoiceProjectScenario scenario, int number) =>
            Warning("SCN-VOICE-LINE-NUMBER",
                $"Clip '{key}' is for line {number} of '{scenario.ScenarioId}', and that line isn't a dialogue line. The line probably moved: relink the clip in the Voice Over window.",
                scenario.AssetPath, scenario.IsText ? number : 0, scenario.IsText ? -1 : number - 1);

        public static CommandTextDialogue FindDialogueAtLineNumber(IReadOnlyList<CommandBase> commands, int number)
        {
            if (commands == null) return null;
            for (int index = 0; index < commands.Count; index++)
                if (commands[index] is CommandTextDialogue dialogue && ScenarioVoiceKeys.LineNumber(dialogue.SourceLine, index) == number)
                    return dialogue;
            return null;
        }

        private static void Warn(ScenarioValidationPass pass, string code, string message) => Warn(pass, pass.Line, pass.Index, code, message);

        private static void Warn(ScenarioValidationPass pass, int line, int index, string code, string message) =>
            pass.Result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Warning, code, message, pass.AssetPath, line, index));

        private static ScenarioDiagnostic Error(string code, string message, string path) =>
            new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, code, message, path);

        private static ScenarioDiagnostic Warning(string code, string message, string path, int line = 0, int index = -1) =>
            new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Warning, code, message, path, line, index);
    }
}
