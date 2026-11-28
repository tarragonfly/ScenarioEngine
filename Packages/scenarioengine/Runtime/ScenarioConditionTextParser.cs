using System;
using System.Collections.Generic;
using System.Text;

using static ScenarioEngine.ScenarioAssignmentParser;
using static ScenarioEngine.ScenarioCommandArguments;
using static ScenarioEngine.ScenarioParseDiagnostics;

namespace ScenarioEngine
{
    /// <summary>Reads if: expressions and condition: lists for @branch and @choice, and builds @branch and @nestbranch commands from them.</summary>
    internal static class ScenarioConditionTextParser
    {
        internal static CommandBase ParseBranchCommand(string keyword, Dictionary<string, string> named,
            List<string> positional, int lineNum, List<string> errors)
        {
            ConditionGroup conditionGroup;
            string trueId;
            string falseId;
            if (named.ContainsKey("if"))
            {
                if (!TryParseBranchIfForm(keyword, named, positional, lineNum, errors, out conditionGroup)) return null;
                trueId = GetMixedString(named, positional, "true", "true", "false");
                falseId = GetMixedString(named, positional, "false", "true", "false");
            }
            else
            {
                if (!TryParseBranchConditionForm(keyword, named, positional, lineNum, errors, out conditionGroup)) return null;
                trueId = GetMixedString(named, positional, "true", "condition", "logic", "true", "false");
                falseId = GetMixedString(named, positional, "false", "condition", "logic", "true", "false");
            }

            if (string.IsNullOrEmpty(trueId) && string.IsNullOrEmpty(falseId))
                return Fail<CommandBase>(errors, lineNum, "@branch requires at least one true or false target.");

            if (!TryParseTargetType(keyword, named, lineNum, errors, out ScenarioTargetType targetType)) return null;
            return CreateBranchCommand(keyword, targetType == ScenarioTargetType.SoScenario, conditionGroup,
                trueId, falseId);
        }

        /// <summary>Parses the if:"expression" form of @branch, where the plain values are only the true and false targets.</summary>
        private static bool TryParseBranchIfForm(string keyword, Dictionary<string, string> named,
            List<string> positional, int lineNum, List<string> errors, out ConditionGroup conditionGroup)
        {
            conditionGroup = null;
            if (named.ContainsKey("condition") || named.ContainsKey("logic"))
                return Fail(errors, lineNum, $"@{keyword}: use if: or condition:, not both.");
            if (positional.Count > 2)
                return Fail(errors, lineNum, $"@{keyword}: too many positional arguments; expected at most 2.");
            return TryParseConditionExpression(keyword, named["if"], lineNum, errors, out conditionGroup);
        }

        /// <summary>Parses the condition:"Key:Op; ..." [logic:All|Any] form of @branch.</summary>
        private static bool TryParseBranchConditionForm(string keyword, Dictionary<string, string> named,
            List<string> positional, int lineNum, List<string> errors, out ConditionGroup conditionGroup)
        {
            conditionGroup = null;
            string conditionRaw = GetMixedString(named, positional, "condition", "condition", "logic", "true", "false");
            string logicRaw = GetMixedString(named, positional, "logic", "condition", "logic", "true", "false") ?? "all";
            if (string.IsNullOrEmpty(conditionRaw))
                return Fail(errors, lineNum, $"@{keyword} requires a condition, for example if:\"Gold > 10\".");
            return TryParseConditionGroup(conditionRaw, logicRaw, lineNum, errors, out conditionGroup);
        }

        /// <summary>The words targettype: accepts, in the order completion offers them; so and asset are shorthands for SoScenario.</summary>
        internal static readonly string[] TargetTypeWords = { "TextScenario", "SoScenario", "text", "so", "asset" };

        /// <summary>The words logic: accepts.</summary>
        internal static readonly string[] LogicWords = { "All", "Any" };

        private static readonly Dictionary<string, ScenarioTargetType> s_targetTypeByWord =
            new Dictionary<string, ScenarioTargetType>(StringComparer.OrdinalIgnoreCase)
            {
                ["TextScenario"] = ScenarioTargetType.TextScenario,
                ["text"] = ScenarioTargetType.TextScenario,
                ["SoScenario"] = ScenarioTargetType.SoScenario,
                ["so"] = ScenarioTargetType.SoScenario,
                ["asset"] = ScenarioTargetType.SoScenario,
            };

        /// <summary>Reads the optional targettype: argument; TextScenario when it is absent.</summary>
        internal static bool TryParseTargetType(string keyword, Dictionary<string, string> named, int lineNum,
            List<string> errors, out ScenarioTargetType targetType)
        {
            targetType = ScenarioTargetType.TextScenario;
            if (!named.TryGetValue("targettype", out string targetTypeRaw)) return true;
            if (s_targetTypeByWord.TryGetValue(targetTypeRaw, out targetType)) return true;
            return Fail(errors, lineNum, $"@{keyword} targettype must be TextScenario or SoScenario.");
        }

        /// <summary>Reads All or Any, in any letter case.</summary>
        internal static bool TryParseLogic(string raw, out LogicMode mode)
        {
            mode = raw.Equals("any", StringComparison.OrdinalIgnoreCase) ? LogicMode.Any : LogicMode.All;
            return mode == LogicMode.Any || raw.Equals("all", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Builds the goto or nest branch command variant for the parsed condition and targets.</summary>
        private static CommandBase CreateBranchCommand(string keyword, bool targetsSoScenarios,
            ConditionGroup condition, string trueId, string falseId)
        {
            bool nests = keyword.Equals("nestbranch", StringComparison.OrdinalIgnoreCase);
            CommandBranchBase branch;
            if (nests) branch = targetsSoScenarios ? new CommandNestScenarioBranch() : new CommandNestTextScenarioBranch();
            else branch = targetsSoScenarios ? new CommandGoToBranch() : new CommandGoToTextBranch();
            branch.Condition = condition;
            branch.ScenarioIdIfTrue = trueId ?? string.Empty;
            branch.ScenarioIdIfFalse = falseId ?? string.Empty;
            return branch;
        }

        /// <summary>Reads an if: expression into a condition group. random() is rejected: conditions run again on restore.</summary>
        internal static bool TryParseConditionExpression(string keyword, string text, int lineNum, List<string> errors,
            out ConditionGroup group)
        {
            group = null;
            if (!ScenarioExpression.TryParse(text, out ScenarioExpression expression, out ScenarioExpressionError error))
            {
                errors.Add(ErrorInArgument(lineNum, "if", error.Start, error.Length, $"@{keyword} if: {error.Message}"));
                return false;
            }

            if (expression.UsesRandom)
            {
                errors.Add(ErrorInArgument(lineNum, "if", 0, text.Length,
                    $"@{keyword} if: random() can only be used in @set or set:. Roll into a variable first, " +
                    "for example @set Roll = random(1, 6), then test if:\"Roll > 3\"."));
                return false;
            }

            group = new ConditionGroup { Expression = expression.Source };
            return true;
        }

        internal static bool TryParseConditionGroup(string conditionRaw, string logicRaw, int lineNum, List<string> errors,
            out ConditionGroup group)
        {
            group = null;
            if (!TryParseLogic(logicRaw, out LogicMode mode))
                return Fail(errors, lineNum, $"Condition logic '{logicRaw}' is invalid. Use All or Any.");
            if (string.IsNullOrWhiteSpace(conditionRaw))
                return Fail(errors, lineNum, "Condition requires at least one Key:Operator entry.");

            group = new ConditionGroup { Mode = mode };
            List<string> conditionTokens = SplitConditionEntries(conditionRaw);
            for (int tokenIndex = 0; tokenIndex < conditionTokens.Count; tokenIndex++)
            {
                string token = conditionTokens[tokenIndex].Trim();
                if (string.IsNullOrEmpty(token)) continue;
                if (!TryParseConditionEntry(token, lineNum, errors, out ScenarioCondition condition)) return false;
                group.Conditions.Add(condition);
            }

            if (group.Conditions.Count == 0) return Fail(errors, lineNum, "Condition requires at least one Key:Operator entry.");
            return true;
        }

        /// <summary>Parses one "Key:Operator[:CompareValue]" entry of a condition list.</summary>
        private static bool TryParseConditionEntry(string token, int lineNum, List<string> errors,
            out ScenarioCondition condition)
        {
            condition = null;
            if (HasCommaSeparatedCondition(token))
                return Fail(errors, lineNum,
                    $"Condition '{token}' uses ','. Use ';' between conditions, for example \"Gold:GreaterThan:10; HasMap:IsTrue\".");
            string[] parts = SplitCondition(token);
            if (parts.Length < 2)
                return Fail(errors, lineNum, $"Condition '{token}' is malformed. Expected Key:Operator or Key:Operator:CompareValue.");
            if (!TryParseConditionOperator(parts[1].Trim(), out ConditionOperator operation))
                return Fail(errors, lineNum,
                    $"Condition uses unknown operator '{parts[1].Trim()}'; valid operators are IsTrue, IsFalse, Equals, NotEquals, GreaterThan, LessThan.");

            condition = new ScenarioCondition
            {
                VariableKey = UnescapeConditionPart(parts[0].Trim()),
                Operator = operation,
                CompareValue = parts.Length >= 3 ? UnescapeConditionPart(parts[2].Trim()) : string.Empty,
            };
            return true;
        }

        private static List<string> SplitConditionEntries(string value)
        {
            List<string> entries = new List<string>();
            int start = 0;
            bool escaped = false;
            for (int index = 0; index < value.Length; index++)
            {
                char current = value[index];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (current == '\\')
                {
                    escaped = true;
                    continue;
                }
                if (current != ';') continue;
                entries.Add(value.Substring(start, index - start));
                start = index + 1;
            }
            entries.Add(value.Substring(start));
            return entries;
        }

        private static string[] SplitCondition(string value)
        {
            List<string> parts = new List<string>(3);
            int start = 0;
            bool escaped = false;
            for (int index = 0; index < value.Length && parts.Count < 2; index++)
            {
                char current = value[index];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (current == '\\')
                {
                    escaped = true;
                    continue;
                }
                if (current != ':') continue;
                parts.Add(value.Substring(start, index - start));
                start = index + 1;
            }
            parts.Add(value.Substring(start));
            return parts.ToArray();
        }

        /// <summary>Turns \; \: and \\ back into ; : and \. Other backslashes stay as written.</summary>
        private static string UnescapeConditionPart(string value)
        {
            StringBuilder result = new StringBuilder(value.Length);
            for (int index = 0; index < value.Length; index++)
            {
                char current = value[index];
                if (current == '\\' && index + 1 < value.Length &&
                    (value[index + 1] == ';' || value[index + 1] == ':' || value[index + 1] == '\\'))
                {
                    result.Append(value[++index]);
                    continue;
                }
                result.Append(current);
            }
            return result.ToString();
        }

        /// <summary>True when an entry looks like two conditions joined by the old ',' separator.</summary>
        private static bool HasCommaSeparatedCondition(string entry)
        {
            for (int comma = entry.IndexOf(','); comma >= 0; comma = entry.IndexOf(',', comma + 1))
            {
                int index = comma + 1;
                SkipWhitespace(entry, ref index);
                if (ReadIdentifier(entry, ref index) == null || index >= entry.Length || entry[index] != ':') continue;
                index++;
                int operatorStart = index;
                while (index < entry.Length && IsAsciiLetter(entry[index])) index++;
                if (TryParseConditionOperator(entry.Substring(operatorStart, index - operatorStart), out _)) return true;
            }
            return false;
        }

        internal static bool TryParseConditionOperator(string raw, out ConditionOperator result)
        {
            switch (raw.ToLowerInvariant())
            {
                case "istrue": result = ConditionOperator.IsTrue; return true;
                case "isfalse": result = ConditionOperator.IsFalse; return true;
                case "equals": result = ConditionOperator.Equals; return true;
                case "notequals": result = ConditionOperator.NotEquals; return true;
                case "greaterthan": result = ConditionOperator.GreaterThan; return true;
                case "lessthan": result = ConditionOperator.LessThan; return true;
                default: result = ConditionOperator.IsTrue; return false;
            }
        }
    }
}