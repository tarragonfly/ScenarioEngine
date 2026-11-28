using System;
using System.Collections.Generic;

using UnityEngine;

using static ScenarioEngine.ScenarioBuiltInCommands;
using static ScenarioEngine.ScenarioCommandArguments;
using static ScenarioEngine.ScenarioConditionTextParser;
using static ScenarioEngine.ScenarioParseDiagnostics;
using static ScenarioEngine.ScenarioTextDocumentBuilder;

namespace ScenarioEngine
{
    /// <summary>
    /// Parses .scn text files into a List of CommandBase objects.
    ///
    /// Syntax overview:
    ///
    ///   // comment               - line comment (also #)
    ///   # comment
    ///
    ///   SPEAKER: dialogue text   - CommandTextDialogue  (speaker name before the colon)
    ///   NAR: narrator text       - CommandTextDialogue  (speaker = "NAR")
    ///
    ///   @delay [time:]1.5        - CommandDelay         (default time = 1.0)
    ///   @goto  [scenario:]Id     - CommandGoToTextScenario
    ///   @nest  [scenario:]Id     - CommandNestTextScenario
    ///   @set   HasMap=true; Gold-=10; Route='market'
    ///                             - CommandSetVariable  (operators = ?= += -= ++ --; see TryParseAssignments)
    ///   @branch condition:"Key:Op[:Compare]; ..." [logic:All|Any] [true:]TrueId [false:]FalseId
    ///           [targettype:TextScenario|SoScenario]
    ///                             - CommandGoToTextBranch
    ///                               Each condition entry: Key:Operator[:CompareValue]
    ///                               Operators: IsTrue IsFalse Equals NotEquals GreaterThan LessThan
    ///                               Omitting a compare value is valid for IsTrue / IsFalse.
    ///                               logic defaults to All (every condition must pass).
    ///                               Examples:
    ///                                 @branch condition:"HasKey:IsTrue" true:ScenA false:ScenB
    ///                                 @branch condition:"Gold:GreaterThan:10; HasKey:IsTrue" logic:All true:Rich false:Poor
    ///   @setgo [name:]DoorObj [active:]true - CommandSetGameObject (by name)
    ///   @log   [msg:]"Hello"     - CommandLog
    ///   @choice [choiceId] [label:]"Label" [target:]ScenarioId - groups consecutive
    ///                               @choice lines into one CommandChoice
    ///
    /// Named args (name:value) take precedence over positional. Quoted values allow spaces.
    /// Commands are case-insensitive. Unknown commands produce errors.
    /// </summary>
    public static class ScenarioTextParser
    {
        private static readonly List<ScenarioTextCommandDescriptor> s_commandDescriptors = BuildCommandDescriptors();

        public static IReadOnlyList<ScenarioTextCommandDescriptor> CommandDescriptors => s_commandDescriptors;

        /// <summary>Parses valid text into a TextScenario. Logs diagnostics and returns null on errors.</summary>
        public static TextScenario Parse(string text, string scenarioId, TextAsset sourceAsset = null)
        {
            if (!TryParse(text, scenarioId, out List<CommandBase> commands, out _, sourceAsset)) return null;
            return new TextScenario(scenarioId, commands, sourceAsset);
        }

        /// <summary>
        /// Parses source text and exposes semantic usages for editor tooling without
        /// asking callers to duplicate the parser grammar with regular expressions.
        /// </summary>
        public static ScenarioTextAnalysis Analyze(string text, string scenarioId, TextAsset sourceAsset = null)
        {
            return ScenarioSemanticAnalyzer.AnalyzeText(text, scenarioId, sourceAsset);
        }

        /// <summary>
        /// Parses source into a lossless editor document. The returned document preserves
        /// all source text, including unknown commands and invalid work-in-progress.
        /// </summary>
        public static ScenarioTextDocument ParseDocument(string text, string scenarioId, TextAsset sourceAsset = null)
        {
            string source = text ?? string.Empty;
            bool previousSuppressLogging = SuppressLogging;
            SuppressLogging = true;
            List<CommandBase> commands;
            List<ScenarioDiagnostic> diagnostics;
            try
            {
                TryParseWithDiagnostics(source, scenarioId, out commands, out diagnostics, sourceAsset, true);
            }
            finally
            {
                SuppressLogging = previousSuppressLogging;
            }
            string newLine = source.Contains("\r\n") ? "\r\n" : "\n";
            List<ScenarioTextDocumentNode> nodes = BuildDocumentNodes(source, commands, diagnostics);
            return new ScenarioTextDocument(source, newLine, nodes, commands, diagnostics);
        }

        /// <summary>
        /// Parses text and returns true if there were no errors (warnings are non-fatal).
        /// <paramref name="errors"/> lists all warnings and errors with line numbers.
        /// </summary>
        public static bool TryParse(string text, string scenarioId,
            out List<CommandBase> commands, out List<string> errors,
            TextAsset sourceAsset = null)
        {
            return TryParse(text, scenarioId, out commands, out errors, sourceAsset, false);
        }

        private static bool TryParse(string text, string scenarioId,
            out List<CommandBase> commands, out List<string> errors,
            TextAsset sourceAsset, bool retainPartialCommands)
        {
            commands = new List<CommandBase>();
            errors = new List<string>();
            ClearErrorColumns();

            if (string.IsNullOrEmpty(text))
                return true;

            string[] lines = text.Replace("\r\n", "\n").Split('\n');

            CommandChoice pendingChoice = null;
            int pendingChoiceLine = 0;

            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                int lineNum = lineIndex + 1;
                string raw = lines[lineIndex];
                string trimmed = raw.Trim();

                if (string.IsNullOrEmpty(trimmed) ||
                    trimmed.StartsWith("//", StringComparison.Ordinal) ||
                    trimmed.StartsWith('#'))
                {
                    FlushChoice(ref pendingChoice, pendingChoiceLine, commands);
                    pendingChoiceLine = 0;
                    continue;
                }

                if (trimmed.StartsWith('@'))
                {
                    ParseCommandLine(raw, trimmed, lineNum, commands, errors,
                        ref pendingChoice, ref pendingChoiceLine);
                    continue;
                }

                int colonIdx = trimmed.IndexOf(':');
                if (colonIdx > 0)
                {
                    FlushChoice(ref pendingChoice, pendingChoiceLine, commands);
                    pendingChoiceLine = 0;
                    CurrentLine = raw;
                    ParseSpeakerDialogueLine(trimmed, colonIdx, lineNum, commands, errors);
                    continue;
                }

                errors.Add(Error(lineNum, $"Unrecognised line (no '@' prefix and no 'SPEAKER: text' format): \"{trimmed}\""));
            }

            FlushChoice(ref pendingChoice, pendingChoiceLine, commands);

            ScenarioTextIds.Apply(commands);
            bool parsed = !HasErrors(errors);
            if (!parsed && !retainPartialCommands) commands.Clear();
            return parsed;
        }

        private static void ParseCommandLine(string raw, string trimmed, int lineNum, List<CommandBase> commands,
            List<string> errors, ref CommandChoice pendingChoice, ref int pendingChoiceLine)
        {
            CurrentLine = raw;
            string keyword = ExtractKeyword(trimmed);
            string argsRaw = trimmed.Substring(1 + keyword.Length).Trim();

            if (!keyword.Equals("choice", StringComparison.OrdinalIgnoreCase))
            {
                FlushChoice(ref pendingChoice, pendingChoiceLine, commands);
                pendingChoiceLine = 0;
                CommandBase cmd = ParseCommand(keyword, argsRaw, lineNum, errors);
                if (cmd != null)
                {
                    cmd.SourceLine = lineNum;
                    commands.Add(cmd);
                }
                return;
            }

            ChoiceEntry entry = ParseChoiceEntry(argsRaw, lineNum, errors, out bool? nestsTarget);
            if (entry != null && nestsTarget.HasValue && pendingChoice != null)
            {
                errors.Add(Error(lineNum, "@choice: nest: goes on the first @choice line of the group and applies to all its options."));
                entry = null;
            }

            if (entry == null)
            {
                FlushChoice(ref pendingChoice, pendingChoiceLine, commands);
                pendingChoiceLine = 0;
                return;
            }

            pendingChoice ??= new CommandChoice { NestsTarget = nestsTarget ?? false };
            if (pendingChoiceLine == 0) pendingChoiceLine = lineNum;
            pendingChoice.Choices.Add(entry);
        }

        private static void ParseSpeakerDialogueLine(string trimmed, int colonIdx, int lineNum,
            List<CommandBase> commands, List<string> errors)
        {
            string speaker = trimmed.Substring(0, colonIdx).Trim();
            string dialogue = ScenarioPlaceholderText.ChangeTextOutsideBraceSpans(trimmed.Substring(colonIdx + 1).Trim(), DecodeEscapes);
            string id = null;
            if (!TryReadTextId(ref dialogue, ref id, lineNum, errors)) return;
            if (!ValidatePlaceholders(dialogue, null, lineNum, errors)) return;
            commands.Add(new CommandTextDialogue
            {
                SpeakerId = speaker,
                DialogueLine = dialogue,
                StableLineId = id,
                SourceLine = lineNum,
            });
        }

        /// <summary>Parses text and returns diagnostics suitable for editor, build, and command-line reporting.</summary>
        public static bool TryParseWithDiagnostics(string text, string scenarioId, out List<CommandBase> commands,
            out List<ScenarioDiagnostic> diagnostics, TextAsset sourceAsset = null)
        {
            return TryParseWithDiagnostics(text, scenarioId, out commands, out diagnostics, sourceAsset, false);
        }

        private static bool TryParseWithDiagnostics(string text, string scenarioId, out List<CommandBase> commands,
            out List<ScenarioDiagnostic> diagnostics, TextAsset sourceAsset, bool retainPartialCommands)
        {
            bool parsed = TryParse(text, scenarioId, out commands, out List<string> errors, sourceAsset,
                retainPartialCommands);
            diagnostics = CreateDiagnostics(text, errors);

            return parsed;
        }

        /// <summary>
        /// Delegate signature for a custom text-scenario keyword handler.
        /// named: parsed name:value pairs. positional: bare values in order.
        /// lineNum and errors are provided for error reporting.
        /// Return a CommandBase instance, or null to signal a parse error.
        /// </summary>
        public delegate CommandBase KeywordHandler(
            System.Collections.Generic.Dictionary<string, string> named,
            System.Collections.Generic.List<string> positional,
            int lineNum,
            System.Collections.Generic.List<string> errors);

        private static readonly Dictionary<string, KeywordHandler> s_customKeywords
            = new Dictionary<string, KeywordHandler>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Registers a handler for a custom @ keyword in .scn text files.
        /// Call this from any assembly at startup (e.g. RuntimeInitializeOnLoadMethod or
        /// Awake on a bootstrap MonoBehaviour) to add project-specific commands.
        /// Keyword matching is case-insensitive.
        /// </summary>
        public static void RegisterKeyword(string keyword, KeywordHandler handler)
        {
            if (string.IsNullOrEmpty(keyword) || handler == null) return;
            s_customKeywords[keyword.ToLowerInvariant()] = handler;
        }

        public static void RegisterKeyword(ScenarioTextCommandDescriptor descriptor, KeywordHandler handler)
        {
            if (descriptor == null || string.IsNullOrWhiteSpace(descriptor.Keyword) || handler == null) return;
            RegisterKeyword(descriptor.Keyword, handler);
            for (int aliasIndex = 0; aliasIndex < descriptor.Aliases.Length; aliasIndex++)
                RegisterKeyword(descriptor.Aliases[aliasIndex], handler);

            for (int descriptorIndex = s_commandDescriptors.Count - 1; descriptorIndex >= 0; descriptorIndex--)
            {
                ScenarioTextCommandDescriptor current = s_commandDescriptors[descriptorIndex];
                if (current.CommandType == descriptor.CommandType ||
                    string.Equals(current.Keyword, descriptor.Keyword, StringComparison.OrdinalIgnoreCase))
                    s_commandDescriptors.RemoveAt(descriptorIndex);
            }
            s_commandDescriptors.Add(descriptor);
        }

        // Takes back a handler RegisterKeyword added, so a test keyword does not outlive its test.
        internal static void UnregisterKeyword(string keyword)
        {
            s_customKeywords.Remove(keyword);
        }

        private static CommandBase ParseCommand(string keyword, string argsRaw, int lineNum, List<string> errors)
        {
            // @set takes the rest of the line as one assignment list, so it skips argument splitting.
            if (FindDescriptor(keyword)?.CommandType == typeof(CommandSetVariable))
                return ParseSetCommand(argsRaw, lineNum, errors);

            if (!HasBalancedQuotes(argsRaw)) return Fail<CommandBase>(errors, lineNum, "Unterminated quoted argument.");

            ScenarioTextCommandDescriptor descriptor = FindDescriptor(keyword);
            string canonicalKeyword = descriptor?.Keyword ?? keyword;
            int argumentErrorCount = errors.Count;
            ParseArguments(argsRaw, keyword, lineNum, errors, out Dictionary<string, string> named,
                out List<string> positional);
            if (errors.Count > argumentErrorCount) return null;
            if (descriptor != null && !ValidateArguments(descriptor, named, positional, lineNum, errors)) return null;

            switch (canonicalKeyword.ToLowerInvariant())
            {
                case "dialogue":
                    return ParseDialogueCommand(named, positional, lineNum, errors);
                case "delay":
                    return ParseDelayCommand(named, positional, lineNum, errors);
                case "goto":
                    return ParseGotoCommand(named, positional, lineNum, errors);
                case "nest":
                    return ParseNestCommand(named, positional, lineNum, errors);
                case "branch":
                case "nestbranch":
                    return ParseBranchCommand(keyword, named, positional, lineNum, errors);
                case "setgo":
                    return ParseSetGameObjectCommand(named, positional, lineNum, errors);
                case "log":
                    return ParseLogCommand(named, positional, lineNum, errors);
                default:
                    return ParseCustomKeywordCommand(keyword, named, positional, lineNum, errors);
            }
        }

        private static CommandBase ParseDialogueCommand(Dictionary<string, string> named, List<string> positional,
            int lineNum, List<string> errors)
        {
            string speaker = GetMixedString(named, positional, "speaker", "speaker", "text", "id");
            string text = GetMixedString(named, positional, "text", "speaker", "text", "id");
            string id = GetMixedString(named, positional, "id", "speaker", "text", "id");
            if (!TryReadTextId(ref text, ref id, lineNum, errors)) return null;
            if (string.IsNullOrWhiteSpace(speaker) || text == null)
                return Fail<CommandBase>(errors, lineNum, "@dialogue requires speaker and text, followed by an optional ID.");
            if (!ValidatePlaceholders(text, "text", lineNum, errors)) return null;
            return new CommandTextDialogue { SpeakerId = speaker, DialogueLine = text, StableLineId = id };
        }

        private static CommandBase ParseDelayCommand(Dictionary<string, string> named, List<string> positional,
            int lineNum, List<string> errors)
        {
            float t = 1.0f;
            string raw = GetMixedString(named, positional, "time", "time");
            if (raw != null && !float.TryParse(raw, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out t))
                return Fail<CommandBase>(errors, lineNum, $"@delay: '{raw}' is not a valid number.");
            return new CommandDelay { DelaySeconds = t };
        }

        private static CommandBase ParseGotoCommand(Dictionary<string, string> named, List<string> positional,
            int lineNum, List<string> errors)
        {
            string id = GetMixedString(named, positional, "scenario", "scenario");
            if (string.IsNullOrEmpty(id))
                return Fail<CommandBase>(errors, lineNum, "@goto requires a scenario ID. Usage: @goto ScenarioId  or  @goto scenario:ScenarioId");
            return new CommandGoToTextScenario { TargetTextScenarioId = id };
        }

        private static CommandBase ParseNestCommand(Dictionary<string, string> named, List<string> positional,
            int lineNum, List<string> errors)
        {
            string id = GetMixedString(named, positional, "scenario", "scenario");
            if (string.IsNullOrEmpty(id))
                return Fail<CommandBase>(errors, lineNum, "@nest requires a scenario ID. Usage: @nest ScenarioId  or  @nest scenario:ScenarioId");
            return new CommandNestTextScenario { TargetTextScenarioId = id };
        }

        private static CommandBase ParseSetGameObjectCommand(Dictionary<string, string> named, List<string> positional,
            int lineNum, List<string> errors)
        {
            string objName = GetMixedString(named, positional, "name", "name", "active");
            if (string.IsNullOrEmpty(objName))
                return Fail<CommandBase>(errors, lineNum, "@setgo requires a GameObject name. Usage: @setgo DoorObj true  or  @setgo name:DoorObj active:true");
            bool active = true;
            string activeRaw = GetMixedString(named, positional, "active", "name", "active");
            if (activeRaw != null && !VariableTypes.TryParseBool(activeRaw, out active))
                return Fail<CommandBase>(errors, lineNum, $"@setgo active value '{activeRaw}' is not a valid boolean.");
            return new CommandSetGameObject { TargetName = objName, IsActive = active };
        }

        private static CommandBase ParseLogCommand(Dictionary<string, string> named, List<string> positional,
            int lineNum, List<string> errors)
        {
            if (named.ContainsKey("msg") && positional.Count > 0)
                return Fail<CommandBase>(errors, lineNum, "@log: positional message text cannot be combined with named argument 'msg'.");
            string msg;
            if (named.TryGetValue("msg", out string namedMessage)) msg = namedMessage;
            else if (positional.Count > 0) msg = string.Join(" ", positional);
            else msg = string.Empty;
            if (string.IsNullOrEmpty(msg)) errors.Add(Warn(lineNum, "@log: empty message."));
            return new CommandLog { Message = msg };
        }

        private static CommandBase ParseCustomKeywordCommand(string keyword, Dictionary<string, string> named,
            List<string> positional, int lineNum, List<string> errors)
        {
            string lowerKeyword = keyword.ToLowerInvariant();
            if (s_customKeywords.TryGetValue(lowerKeyword, out KeywordHandler handler))
                return handler(named, positional, lineNum, errors);
            return Fail<CommandBase>(errors, lineNum,
                $"Unknown command '@{keyword}'. If this is a project-specific command, register it via ScenarioTextParser.RegisterKeyword(\"{keyword}\", ...).");
        }

        private static ChoiceEntry ParseChoiceEntry(string argsRaw, int lineNum, List<string> errors, out bool? nestsTarget)
        {
            nestsTarget = null;
            if (!HasBalancedQuotes(argsRaw)) return Fail<ChoiceEntry>(errors, lineNum, "Unterminated quoted argument.");
            int argumentErrorCount = errors.Count;
            ParseArguments(argsRaw, "choice", lineNum, errors, out Dictionary<string, string> named,
                out List<string> positional);
            if (errors.Count > argumentErrorCount) return null;
            ScenarioTextCommandDescriptor descriptor = FindDescriptor("choice");
            if (descriptor != null && !ValidateArguments(descriptor, named, positional, lineNum, errors))
                return null;

            if (!TryParseTargetType("choice", named, lineNum, errors, out ScenarioTargetType targetType)) return null;
            BindChoiceArguments(named, positional, out string choiceId, out string label, out string targetId);
            ChoiceEntry entry = CreateChoiceEntry(choiceId, label, targetId, targetType, lineNum, errors);
            if (entry == null) return null;
            if (!TryParseChoiceAvailability(named, entry, lineNum, errors)) return null;
            if (!TryParseChoiceUnavailableBehavior(named, entry, lineNum, errors)) return null;
            if (!TryParseChoiceUnavailableReason(named, entry, lineNum, errors)) return null;
            if (!TryParseChoiceAssignments(named, entry, lineNum, errors)) return null;
            if (named.TryGetValue("nest", out string nestRaw))
            {
                if (!VariableTypes.TryParseBool(nestRaw, out bool nests))
                    return Fail<ChoiceEntry>(errors, lineNum, $"@choice nest value '{nestRaw}' is not a valid boolean.");
                nestsTarget = nests;
            }

            return entry;
        }

        /// <summary>Binds the choice ID, label and target from named arguments first, then positional values.</summary>
        private static void BindChoiceArguments(Dictionary<string, string> named, List<string> positional,
            out string choiceId, out string label, out string targetId)
        {
            choiceId = named.TryGetValue("id", out string iv) ? iv : null;
            label = named.TryGetValue("label", out string lv) ? lv : null;
            targetId = named.TryGetValue("target", out string tv) ? tv : null;

            // Positional order is [id] label target. One positional more than the label/target slots
            // still open is the optional choice ID: @choice BuyMap "Buy a map" MarketBuy.
            int openSlots = (label == null ? 1 : 0) + (targetId == null ? 1 : 0);
            int pos = 0;
            if (choiceId == null && positional.Count > openSlots) choiceId = positional[pos++];
            if (label == null && pos < positional.Count) label = positional[pos++];
            if (targetId == null && pos < positional.Count) targetId = positional[pos];
        }

        private static ChoiceEntry CreateChoiceEntry(string choiceId, string label, string targetId,
            ScenarioTargetType targetType, int lineNum, List<string> errors)
        {
            if (!string.IsNullOrEmpty(choiceId) && !ChoiceEntry.IsValidChoiceId(choiceId))
                return Fail<ChoiceEntry>(errors, lineNum,
                    $"@choice: choice ID '{choiceId}' must start with a letter and use only letters, digits or '_'. " +
                    "Usage: @choice BuyMap \"Buy a map\" MarketBuy");

            string labelLineId = null;
            if (!TryReadTextId(ref label, ref labelLineId, lineNum, errors)) return null;
            if (!ValidatePlaceholders(label, "label", lineNum, errors)) return null;
            if (string.IsNullOrEmpty(label))
                return Fail<ChoiceEntry>(errors, lineNum,
                    "@choice: missing label. Usage: @choice [ChoiceId] \"Label\" TargetScenarioId  or  @choice id:ChoiceId label:\"Label\" target:Id");
            if (string.IsNullOrEmpty(targetId))
                return Fail<ChoiceEntry>(errors, lineNum, $"@choice '{label}': missing target scenario ID. Usage: @choice \"Label\" TargetScenarioId");

            ChoiceEntry entry = new ChoiceEntry
            {
                ChoiceId = choiceId ?? string.Empty,
                Label = label,
                StableLabelLineId = labelLineId,
                TargetType = targetType,
            };
            if (targetType == ScenarioTargetType.SoScenario)
                entry.SoScenarioId = targetId;
            else
                entry.TextScenarioId = targetId;
            return entry;
        }

        /// <summary>Reads the optional if: or condition:/logic: arguments into the entry's availability condition.</summary>
        private static bool TryParseChoiceAvailability(Dictionary<string, string> named, ChoiceEntry entry,
            int lineNum, List<string> errors)
        {
            if (named.TryGetValue("logic", out string choiceLogic) && !TryParseLogic(choiceLogic, out _))
                return Fail(errors, lineNum, $"@choice logic '{choiceLogic}' is invalid. Use All or Any.");

            if (named.TryGetValue("if", out string ifRaw))
            {
                if (named.ContainsKey("condition") || named.ContainsKey("logic"))
                    return Fail(errors, lineNum, "@choice: use if: or condition:, not both.");
                if (!TryParseConditionExpression("choice", ifRaw, lineNum, errors, out ConditionGroup expressionGroup)) return false;
                entry.AvailabilityCondition = expressionGroup;
            }
            else if (named.TryGetValue("condition", out string conditionRaw))
            {
                string logicRaw = named.TryGetValue("logic", out string parsedLogic) ? parsedLogic : "all";
                if (!TryParseConditionGroup(conditionRaw, logicRaw, lineNum, errors, out ConditionGroup conditionGroup))
                    return false;
                entry.AvailabilityCondition = conditionGroup;
            }

            return true;
        }

        /// <summary>Reads the optional unavailable: argument (Hidden or Disabled) into the entry.</summary>
        private static bool TryParseChoiceUnavailableBehavior(Dictionary<string, string> named, ChoiceEntry entry,
            int lineNum, List<string> errors)
        {
            if (!named.TryGetValue("unavailable", out string unavailableRaw)) return true;
            if (unavailableRaw.Equals("hidden", StringComparison.OrdinalIgnoreCase))
            {
                entry.UnavailableBehavior = UnavailableChoiceBehavior.Hidden;
                return true;
            }
            if (unavailableRaw.Equals("disabled", StringComparison.OrdinalIgnoreCase))
            {
                entry.UnavailableBehavior = UnavailableChoiceBehavior.Disabled;
                return true;
            }
            return Fail(errors, lineNum, "@choice unavailable must be Hidden or Disabled.");
        }

        private static bool TryParseChoiceUnavailableReason(Dictionary<string, string> named, ChoiceEntry entry,
            int lineNum, List<string> errors)
        {
            if (!named.TryGetValue("reason", out string reason)) return true;
            string reasonLineId = null;
            if (!TryReadTextId(ref reason, ref reasonLineId, lineNum, errors)) return false;
            if (!ValidatePlaceholders(reason, "reason", lineNum, errors)) return false;
            entry.UnavailableReason = reason;
            entry.StableUnavailableReasonLineId = reasonLineId;
            return true;
        }

        /// <summary>Reads the optional set: assignment list applied when the choice is picked.</summary>
        private static bool TryParseChoiceAssignments(Dictionary<string, string> named, ChoiceEntry entry,
            int lineNum, List<string> errors)
        {
            if (!named.TryGetValue("set", out string assignmentText)) return true;
            if (!ScenarioAssignmentParser.TryParseAssignments(assignmentText, out List<VariableAssignment> assignments, out string assignmentError,
                    out int errorIndex, out int errorLength))
            {
                errors.Add(ErrorInArgument(lineNum, "set", errorIndex, errorLength, $"@choice set: {assignmentError}"));
                return false;
            }
            entry.Assignments = assignments;
            return true;
        }

        private static int FindPlaceholderTextStart(string text, string argumentName)
        {
            if (CurrentLine == null) return -1;
            if (argumentName == null) return CurrentLine.IndexOf(text, StringComparison.Ordinal);

            int namedValueStart = FindArgumentValueStart(argumentName);
            if (namedValueStart < 0) return FindPositionalValueStart(text);
            return string.CompareOrdinal(CurrentLine, namedValueStart, text, 0, text.Length) == 0 ? namedValueStart : -1;
        }

        private static bool ValidatePlaceholders(string text, string argumentName, int lineNum, List<string> errors)
        {
            if (!ScenarioPlaceholderText.ContainsBraces(text)) return true;
            if (ScenarioPlaceholderText.TryParse(text, out _, out ScenarioExpressionError error)) return true;
            int textStart = FindPlaceholderTextStart(text, argumentName);
            int startColumn = textStart + error.Start + 1;
            if (textStart >= 0) errors.Add(ErrorAt(lineNum, startColumn, startColumn + Math.Max(1, error.Length) - 1, error.Message));
            else if (CurrentLine == null) errors.Add(Error(lineNum, error.Message));
            else errors.Add(ErrorAt(lineNum, CurrentLine.Length - CurrentLine.TrimStart().Length + 1, CurrentLine.Length, error.Message));
            return false;
        }

        private static CommandBase ParseSetCommand(string argsRaw, int lineNum, List<string> errors)
        {
            if (IsRemovedNamedSetForm(argsRaw))
                return Fail<CommandBase>(errors, lineNum,
                    "@set key= value= type= was replaced. Write the assignment directly, for example @set Gold=10 or @set HasMap=true; Gold-=10.");

            if (!ScenarioAssignmentParser.TryParseAssignments(argsRaw, out List<VariableAssignment> assignments, out string error,
                    out int errorIndex, out int errorLength))
            {
                int argsStart = CurrentLine?.IndexOf(argsRaw, StringComparison.Ordinal) ?? -1;
                errors.Add(argsStart < 0
                    ? Error(lineNum, "@set: " + error)
                    : ErrorAt(lineNum, argsStart + errorIndex + 1, argsStart + errorIndex + Math.Max(1, errorLength), "@set: " + error));
                return null;
            }
            if (assignments.Count == 0)
                return Fail<CommandBase>(errors, lineNum, "@set needs at least one assignment, for example @set HasMap=true or @set Gold+=5.");
            return new CommandSetVariable { Assignments = assignments };
        }

        /// <summary>Recognises the old "@set key=Name value=X type=T" form so writers get a clear migration message.</summary>
        private static bool IsRemovedNamedSetForm(string argsRaw)
        {
            string text = argsRaw?.TrimStart() ?? string.Empty;
            if (!text.StartsWith("key", StringComparison.OrdinalIgnoreCase)) return false;
            int index = 3;
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
            if (index >= text.Length || text[index] != '=') return false;
            return text.IndexOf(" value=", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf(" type=", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Parses a semicolon-separated assignment list shared by @set and @choice set:
        /// <c>Key=Value</c>, <c>Key?=Value</c> (only when unset), <c>Key+=Number</c>, <c>Key-=Number</c>,
        /// <c>Key++</c> and <c>Key--</c>. A value is an expression (<see cref="ScenarioExpression"/>): a literal
        /// (true/false, an invariant number, 'text' or "text"), another variable's key to copy, or a calculation
        /// such as <c>Gold - Price * 2</c>. Literals and plain keys keep their own value kinds; anything else is
        /// stored as <see cref="VariableValueKind.Expression"/> text. Errors start with the 1-based column.
        /// </summary>
        public static bool TryParseAssignments(string text, out List<VariableAssignment> assignments, out string error)
            => ScenarioAssignmentParser.TryParseAssignments(text, out assignments, out error, out _, out _);

        private static void FlushChoice(ref CommandChoice pending, int sourceLine, List<CommandBase> commands)
        {
            if (pending == null) return;
            pending.SourceLine = sourceLine;
            commands.Add(pending);
            pending = null;
        }

        /// <summary>
        /// Index of the ':' that ends a named argument's name in one argument token (as in true:Rich or
        /// if:"Gold > 10"), or -1 when the token is a positional value. Completion and search use the same
        /// rule as the parser. A name the command does not declare stays positional when the command takes
        /// free text (@log Note: check this) or when it reads as a condition (Gold:GreaterThan:10), so colons
        /// in those values need no quotes.
        /// </summary>
        public static int FindNamedArgumentColon(string token, string keyword)
            => ScenarioCommandArguments.FindNamedArgumentColon(token, string.IsNullOrEmpty(keyword) ? null : FindDescriptor(keyword));

        /// <summary>The tokens of a command line, split on whitespace outside double quotes; the quotes stay on, as the parser reads them.</summary>
        public static List<string> SplitArguments(string line)
        {
            return ScenarioCommandArguments.Tokenize(line);
        }

        /// <summary>True when an odd run of backslashes escapes the character at <paramref name="index"/>.</summary>
        public static bool IsEscaped(string text, int index)
        {
            return ScenarioCommandArguments.IsEscaped(text, index);
        }

        /// <summary>The descriptor whose keyword or alias is <paramref name="keyword"/>, or null for an unknown command.</summary>
        public static ScenarioTextCommandDescriptor FindDescriptor(string keyword)
        {
            for (int descriptorIndex = 0; descriptorIndex < s_commandDescriptors.Count; descriptorIndex++)
            {
                if (s_commandDescriptors[descriptorIndex].AcceptsKeyword(keyword))
                    return s_commandDescriptors[descriptorIndex];
            }
            return null;
        }
    }
}