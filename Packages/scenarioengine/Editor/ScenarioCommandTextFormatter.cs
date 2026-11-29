using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ScenarioEngine.Editor
{
    public static class ScenarioCommandTextFormatter
    {
        public static bool CanFormat(CommandBase command)
        {
            if (!ScenarioCommandCatalog.TryGetDescriptor(command.GetType(), out ScenarioCommandDescriptor descriptor))
                return false;
            bool hasDedicatedFormatter = command is CommandTextDialogue or CommandGoToBranch or
                CommandNestScenarioBranch;
            return (hasDedicatedFormatter || descriptor.SupportsVisualTextEditing) && TryFormat(command, out _);
        }

        public static bool CanRoundTrip(CommandBase command)
        {
            if (!TryFormat(command, out string firstSource)) return false;
            ScenarioTextDocument probe = ScenarioTextParser.ParseDocument(firstSource, "test");
            if (probe.Commands.Count != 1) return false;
            return TryFormat(probe.Commands[0], out string secondSource) &&
                   string.Equals(firstSource, secondSource, System.StringComparison.Ordinal);
        }

        public static bool TryFormat(CommandBase command, out string text)
        {
            text = null;
            switch (command)
            {
                case CommandTextDialogue dialogue:
                    return TryFormatDialogue(dialogue, out text);
                case CommandDelay delay:
                    text = $"@{Keyword(typeof(CommandDelay))} {Argument(typeof(CommandDelay), "time")}:" +
                           delay.DelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                case CommandLog log:
                    text = $"@{Keyword(typeof(CommandLog))} {Argument(typeof(CommandLog), "msg")}:{Quote(log.Message ?? string.Empty)}";
                    return true;
                case CommandSetVariable set:
                    if (set.Assignments == null || set.Assignments.Count == 0 || !CanFormatAssignments(set.Assignments))
                        return false;
                    text = $"@{Keyword(typeof(CommandSetVariable))} {VariableAssignment.Format(set.Assignments)}";
                    return true;
                case CommandGoToTextScenario goTo:
                    if (string.IsNullOrEmpty(goTo.TargetTextScenarioId)) return false;
                    text = $"@{Keyword(typeof(CommandGoToTextScenario))} " +
                           $"{Argument(typeof(CommandGoToTextScenario), "scenario")}:{Quote(goTo.TargetTextScenarioId)}";
                    return true;
                case CommandNestTextScenario nest:
                    if (string.IsNullOrEmpty(nest.TargetTextScenarioId)) return false;
                    text = $"@{Keyword(typeof(CommandNestTextScenario))} " +
                           $"{Argument(typeof(CommandNestTextScenario), "scenario")}:{Quote(nest.TargetTextScenarioId)}";
                    return true;
                case CommandBranchBase branch:
                    bool nests = branch is CommandNestScenarioBranch or CommandNestTextScenarioBranch;
                    text = FormatBranch("@" + Keyword(nests ? typeof(CommandNestTextScenarioBranch) : typeof(CommandGoToTextBranch)),
                        branch.Condition, branch.ScenarioIdIfTrue, branch.ScenarioIdIfFalse, branch.TargetsSoScenarios);
                    return text != null;
                case CommandSetGameObject setGameObject:
                    if (string.IsNullOrEmpty(setGameObject.TargetName)) return false;
                    text = $"@{Keyword(typeof(CommandSetGameObject))} " +
                           $"{Argument(typeof(CommandSetGameObject), "name")}:{Quote(setGameObject.TargetName)} " +
                           $"{Argument(typeof(CommandSetGameObject), "active")}:{setGameObject.IsActive.ToString().ToLowerInvariant()}";
                    return true;
                case CommandChoice choice:
                    text = FormatChoices(choice);
                    return text != null;
                case CommandVoice voice:
                    text = FormatVoice(voice);
                    return text != null;
                default:
                    return TryFormatDiscoveredCommand(command, out text);
            }
        }

        private static bool TryFormatDialogue(CommandTextDialogue dialogue, out string text)
        {
            text = null;
            if (string.IsNullOrWhiteSpace(dialogue.SpeakerId)) return false;
            string prose = dialogue.DialogueLine ?? string.Empty;
            string stableId = string.IsNullOrWhiteSpace(dialogue.StableLineId) ? null : dialogue.StableLineId;
            if (stableId != null && !ScenarioTextIdMarker.CanWrite(stableId))
            {
                text = $"@dialogue speaker:{Quote(dialogue.SpeakerId)} " +
                       $"text:{Quote(ScenarioTextIdMarker.Write(prose, null))} id:{Quote(stableId)}";
                return true;
            }
            string markedText = ScenarioTextIdMarker.Write(prose, stableId);
            text = $"@dialogue speaker:{Quote(dialogue.SpeakerId)} text:{Quote(markedText)}";
            string ordinary = $"{dialogue.SpeakerId}: {ScenarioPlaceholderText.ChangeTextOutsideBraceSpans(markedText, Escape)}";
            if (ParsesBackToTheSameDialogue(ordinary, dialogue.SpeakerId, prose, stableId)) text = ordinary;
            return true;
        }

        private static string FormatVoice(CommandVoice voice)
        {
            if (string.IsNullOrEmpty(voice.Key)) return null;
            StringBuilder builder = new StringBuilder("@").Append(Keyword(typeof(CommandVoice))).Append(' ');
            builder.Append(ScenarioVoiceKeys.HasOnlyAllowedCharacters(voice.Key) ? voice.Key : Quote(voice.Key));
            if (voice.Keep) builder.Append(' ').Append(Argument(typeof(CommandVoice), "keep")).Append(":true");
            if (voice.Loop) builder.Append(' ').Append(Argument(typeof(CommandVoice), "loop")).Append(":true");
            if (Math.Abs(voice.Volume - 1f) > 0.0001f)
                builder.Append(' ').Append(Argument(typeof(CommandVoice), "volume")).Append(':')
                    .Append(voice.Volume.ToString(CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private static bool ParsesBackToTheSameDialogue(string line, string speakerId, string prose, string stableId)
        {
            ScenarioTextDocument parsed = ScenarioTextParser.ParseDocument(line, "format");
            if (parsed.Diagnostics.Count != 0 || parsed.Commands.Count != 1) return false;
            return parsed.Commands[0] is CommandTextDialogue roundTrip && roundTrip.SpeakerId == speakerId &&
                   roundTrip.DialogueLine == prose && roundTrip.StableLineId == stableId;
        }

        private static bool TryFormatDiscoveredCommand(CommandBase command, out string text)
        {
            text = null;
            if (!ScenarioCommandCatalog.TryGetDescriptor(command.GetType(), out ScenarioCommandDescriptor descriptor) ||
                !descriptor.SupportsText) return false;

            StringBuilder builder = new System.Text.StringBuilder("@");
            builder.Append(descriptor.Keyword);
            for (int argumentIndex = 0; argumentIndex < descriptor.TextArguments.Count; argumentIndex++)
            {
                ScenarioTextArgumentDescriptor argument = descriptor.TextArguments[argumentIndex];
                if (argument.Field == null) return false;
                object value = argument.Field.GetValue(command);
                builder.Append(' ').Append(argument.Name).Append(':');
                AppendValue(builder, value, argument.Field.FieldType, argument.Quote);
            }

            text = builder.ToString();
            return true;
        }

        private static void AppendValue(System.Text.StringBuilder builder, object value, Type type, bool quote)
        {
            string formattedValue = type == typeof(bool)
                ? ((bool)value).ToString().ToLowerInvariant()
                : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            if (type == typeof(string) || quote)
            {
                builder.Append(Quote(formattedValue));
                return;
            }

            builder.Append(formattedValue);
        }

        private static string FormatChoices(CommandChoice choice)
        {
            if (choice.Choices == null || choice.Choices.Count == 0)
                return null;
            List<string> lines = new List<string>();
            for (int index = 0; index < choice.Choices.Count; index++)
            {
                ChoiceEntry entry = choice.Choices[index];
                if (entry == null) continue;
                string line = FormatChoiceOptionLine(entry);
                if (line == null) return null;
                if (lines.Count == 0 && choice.NestsTarget) line += $" {Argument(typeof(CommandChoice), "nest")}:true";
                lines.Add(line);
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        /// <summary>One @choice line for a choice option; null when the option cannot be written as text.</summary>
        private static string FormatChoiceOptionLine(ChoiceEntry entry)
        {
            if (string.IsNullOrEmpty(entry.Label) || string.IsNullOrEmpty(entry.ResolvedTargetId)) return null;
            string availability = FormatChoiceAvailability(entry);
            if (availability == null) return null;
            string targetType = entry.TargetType == ScenarioTargetType.SoScenario
                ? $" {Argument(typeof(CommandChoice), "targettype")}:SoScenario"
                : string.Empty;
            if (!string.IsNullOrEmpty(entry.ChoiceId) && !ChoiceEntry.IsValidChoiceId(entry.ChoiceId)) return null;
            if (!TryWriteMarkedText(entry.Label, entry.StableLabelLineId, out string label)) return null;
            string choiceId = string.IsNullOrEmpty(entry.ChoiceId)
                ? string.Empty
                : $"{Argument(typeof(CommandChoice), "id")}:{entry.ChoiceId} ";
            if (!CanFormatAssignments(entry.Assignments)) return null;
            string assignments = entry.Assignments == null || entry.Assignments.Count == 0
                ? string.Empty
                : $" {Argument(typeof(CommandChoice), "set")}:{Quote(VariableAssignment.Format(entry.Assignments))}";
            return $"@{Keyword(typeof(CommandChoice))} {choiceId}" +
                   $"{Argument(typeof(CommandChoice), "label")}:{Quote(label)} " +
                   $"{Argument(typeof(CommandChoice), "target")}:{Quote(entry.ResolvedTargetId)}" +
                   $"{targetType}{availability}{assignments}";
        }

        /// <summary>
        /// Only lists the text parser can read back: valid keys, literals that parse as their kind, and expressions
        /// that parse. Asset-authored assignments can hold anything, so they are checked before writing text.
        /// </summary>
        private static bool CanFormatAssignments(List<VariableAssignment> assignments)
        {
            if (assignments == null) return true;
            for (int index = 0; index < assignments.Count; index++)
            {
                VariableAssignment assignment = assignments[index];
                if (assignment == null || !VariableAssignment.IsValidKey(assignment.VariableKey)) return false;
                bool isArithmetic = assignment.Operation == VariableAssignmentOperation.Add ||
                                    assignment.Operation == VariableAssignmentOperation.Subtract;
                bool valueIsValid = assignment.ValueKind switch
                {
                    VariableValueKind.Variable => VariableAssignment.IsValidKey(assignment.Value),
                    VariableValueKind.Expression => assignment.TryGetExpression(out _, out _),
                    _ => VariableAssignment.TryParseLiteral(assignment.ValueKind, assignment.Value, out _) &&
                         (!isArithmetic || assignment.ValueKind == VariableValueKind.Int || assignment.ValueKind == VariableValueKind.Float),
                };
                if (!valueIsValid) return false;
            }
            return true;
        }

        private static string FormatBranch(string keyword, ConditionGroup condition, string trueId, string falseId,
            bool targetsSoScenarios = false)
        {
            if (condition == null || !condition.HasCondition) return null;
            Type descriptorType = keyword.Contains("nestbranch")
                ? typeof(CommandNestTextScenarioBranch)
                : typeof(CommandGoToTextBranch);
            string targetType = targetsSoScenarios
                ? $" {Argument(descriptorType, "targettype")}:SoScenario"
                : string.Empty;
            if (string.IsNullOrEmpty(trueId) && string.IsNullOrEmpty(falseId)) return null;
            if (condition.UsesExpression)
            {
                if (!CanFormatConditionExpression(condition)) return null;
                return $"{keyword} {Argument(descriptorType, "if")}:{Quote(condition.Expression.Trim())} " +
                       $"{Argument(descriptorType, "true")}:{Quote(trueId ?? string.Empty)} " +
                       $"{Argument(descriptorType, "false")}:{Quote(falseId ?? string.Empty)}{targetType}";
            }

            string conditionText = FormatConditionGroup(condition);
            if (string.IsNullOrEmpty(conditionText)) return null;
            string logic = condition.Mode == LogicMode.Any ? "Any" : "All";
            return $"{keyword} {Argument(descriptorType, "condition")}:{Quote(conditionText)} " +
                   $"{Argument(descriptorType, "logic")}:{logic} " +
                   $"{Argument(descriptorType, "true")}:{Quote(trueId ?? string.Empty)} " +
                   $"{Argument(descriptorType, "false")}:{Quote(falseId ?? string.Empty)}{targetType}";
        }

        private static string FormatChoiceAvailability(ChoiceEntry entry)
        {
            string availability = string.Empty;
            bool hasCondition = entry.AvailabilityCondition != null && entry.AvailabilityCondition.HasCondition;
            bool hasReason = !string.IsNullOrEmpty(entry.UnavailableReason);
            if (!hasCondition && entry.UnavailableBehavior == UnavailableChoiceBehavior.Disabled &&
                !hasReason) return availability;
            if (hasCondition && entry.AvailabilityCondition.UsesExpression)
            {
                if (!CanFormatConditionExpression(entry.AvailabilityCondition)) return null;
                availability = $" {Argument(typeof(CommandChoice), "if")}:{Quote(entry.AvailabilityCondition.Expression.Trim())}";
            }
            else if (hasCondition)
            {
                string condition = FormatConditionGroup(entry.AvailabilityCondition);
                if (string.IsNullOrEmpty(condition)) return null;
                availability = $" {Argument(typeof(CommandChoice), "condition")}:{Quote(condition)} " +
                               $"{Argument(typeof(CommandChoice), "logic")}:{entry.AvailabilityCondition.Mode}";
            }
            availability += entry.UnavailableBehavior == UnavailableChoiceBehavior.Hidden
                ? $" {Argument(typeof(CommandChoice), "unavailable")}:Hidden"
                : $" {Argument(typeof(CommandChoice), "unavailable")}:Disabled";
            if (hasReason)
            {
                if (!TryWriteMarkedText(entry.UnavailableReason, entry.StableUnavailableReasonLineId, out string reason)) return null;
                availability += $" {Argument(typeof(CommandChoice), "reason")}:{Quote(reason)}";
            }
            return availability;
        }

        /// <summary>
        /// Text has one condition form per command, and if: rejects random(), so an asset condition with both an
        /// expression and a list, or with a roll, cannot be written as text.
        /// </summary>
        private static bool CanFormatConditionExpression(ConditionGroup condition)
        {
            if (condition.Conditions != null && condition.Conditions.Count > 0) return false;
            return condition.TryGetExpression(out ScenarioExpression expression, out _) && !expression.UsesRandom;
        }

        /// <summary>Choice label and reason line IDs exist in text only as trailing |#ID| markers.</summary>
        private static bool TryWriteMarkedText(string text, string stableLineId, out string markedText)
        {
            markedText = null;
            if (!string.IsNullOrEmpty(stableLineId) && !ScenarioTextIdMarker.CanWrite(stableLineId)) return false;
            markedText = ScenarioTextIdMarker.Write(text, stableLineId);
            return true;
        }

        private static string FormatConditionGroup(ConditionGroup condition)
        {
            List<string> parts = new List<string>();
            for (int index = 0; index < condition.Conditions.Count; index++)
            {
                ScenarioCondition item = condition.Conditions[index];
                if (item == null) continue;
                if (string.IsNullOrEmpty(item.VariableKey)) return string.Empty;
                string part = $"{EscapeConditionPart(item.VariableKey)}:{item.Operator}";
                if (item.Operator != ConditionOperator.IsTrue && item.Operator != ConditionOperator.IsFalse)
                    part += $":{EscapeConditionPart(item.CompareValue ?? string.Empty)}";
                parts.Add(part);
            }

            return parts.Count == 0 ? string.Empty : string.Join("; ", parts);
        }

        private static string Quote(string value)
        {
            return $"\"{Escape(value ?? string.Empty)}\"";
        }

        private static string Keyword(Type commandType)
        {
            IReadOnlyList<ScenarioTextCommandDescriptor> descriptors = ScenarioTextParser.CommandDescriptors;
            for (int index = 0; index < descriptors.Count; index++)
            {
                if (descriptors[index].CommandType == commandType) return descriptors[index].Keyword;
            }
            return string.Empty;
        }

        private static string Argument(Type commandType, string name)
        {
            IReadOnlyList<ScenarioTextCommandDescriptor> descriptors = ScenarioTextParser.CommandDescriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                if (descriptors[descriptorIndex].CommandType != commandType) continue;
                ScenarioEngine.ScenarioTextArgumentDescriptor argument =
                    descriptors[descriptorIndex].FindArgument(name);
                return argument?.Name ?? name;
            }
            return name;
        }

        private static string Escape(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r")
                .Replace("\n", "\\n").Replace("\t", "\\t");
        }

        private static string EscapeConditionPart(string value)
        {
            return value.Replace("\\", "\\\\").Replace(";", "\\;").Replace(":", "\\:");
        }
    }
}