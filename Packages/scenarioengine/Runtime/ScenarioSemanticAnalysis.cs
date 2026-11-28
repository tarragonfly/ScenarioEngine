using System;
using System.Collections.Generic;
using System.IO;

using UnityEngine;

namespace ScenarioEngine
{
    public enum ScenarioVariableUsageKind
    {
        Read,
        Write,
    }

    [Serializable]
    public sealed class ScenarioSourceRange
    {
        public int StartLine;
        public int StartColumn;
        public int EndLine;
        public int EndColumn;
        public int CommandIndex;
    }

    [Serializable]
    public sealed class ScenarioVariableUsage
    {
        public string Key;
        /// <summary>For writes: the literal's type. Unused for reads and for copies from another variable.</summary>
        public VariableType Type;
        public ScenarioVariableUsageKind Kind;
        /// <summary>For writes: how the value is written (=, ?=, +=, -=).</summary>
        public VariableAssignmentOperation Operation;
        /// <summary>For writes: literal kind, Variable when copying <see cref="CopiedFromKey"/>, or Expression.</summary>
        public VariableValueKind ValueKind;
        public string CopiedFromKey;
        /// <summary>For writes whose value is a calculation: the expression text.</summary>
        public string Expression;
        /// <summary>For reads: true for GreaterThan/LessThan conditions, which need a number.</summary>
        public bool ComparesNumber;
        public ScenarioSourceRange Range;

        public bool IsCopy => Kind == ScenarioVariableUsageKind.Write && ValueKind == VariableValueKind.Variable;

        /// <summary>A write whose type comes from other variables: a copy or an expression.</summary>
        public bool TakesTypeFromVariables => Kind == ScenarioVariableUsageKind.Write &&
                                              (ValueKind == VariableValueKind.Variable || ValueKind == VariableValueKind.Expression);
    }

    /// <summary>An if: condition, kept so validation can check that it gives true or false.</summary>
    [Serializable]
    public sealed class ScenarioConditionExpressionUsage
    {
        public string Expression;
        public ScenarioSourceRange Range;
    }

    [Serializable]
    public sealed class ScenarioTextPlaceholderUsage
    {
        public string Expression;
        public ScenarioSourceRange Range;
    }

    [Serializable]
    public sealed class ScenarioReferenceUsage
    {
        public string TargetId;
        public string RequiredKind;
        public string EdgeKind;
        public string Label;
        public ScenarioSourceRange Range;
    }

    public sealed class ScenarioTextAnalysis
    {
        public readonly List<CommandBase> Commands = new List<CommandBase>();
        public readonly List<ScenarioDiagnostic> Diagnostics = new List<ScenarioDiagnostic>();
        public readonly List<ScenarioVariableUsage> VariableUsages = new List<ScenarioVariableUsage>();
        public readonly List<ScenarioConditionExpressionUsage> ConditionExpressions = new List<ScenarioConditionExpressionUsage>();
        public readonly List<ScenarioTextPlaceholderUsage> TextPlaceholders = new List<ScenarioTextPlaceholderUsage>();
        public readonly List<ScenarioReferenceUsage> References = new List<ScenarioReferenceUsage>();
    }

    public static class ScenarioSemanticAnalyzer
    {
        public static ScenarioTextAnalysis AnalyzeText(string text, string scenarioId, TextAsset sourceAsset = null)
        {
            ScenarioTextAnalysis analysis = new ScenarioTextAnalysis();
            ScenarioTextParser.TryParseWithDiagnostics(text, scenarioId, out List<CommandBase> commands,
                out List<ScenarioDiagnostic> diagnostics, sourceAsset);
            analysis.Commands.AddRange(commands);
            analysis.Diagnostics.AddRange(diagnostics);

            string[] lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            CollectCommandMetadata(analysis, commands, lines);
            return analysis;
        }

        public static ScenarioTextAnalysis AnalyzeCommands(IReadOnlyList<CommandBase> commands)
        {
            ScenarioTextAnalysis analysis = new ScenarioTextAnalysis();
            if (commands == null) return analysis;

            for (int i = 0; i < commands.Count; i++)
            {
                analysis.Commands.Add(commands[i]);
            }

            CollectCommandMetadata(analysis, commands, null);
            return analysis;
        }

        private static void CollectCommandMetadata(ScenarioTextAnalysis analysis, IReadOnlyList<CommandBase> commands,
            string[] lines)
        {
            if (commands == null) return;

            for (int commandIndex = 0; commandIndex < commands.Count; commandIndex++)
            {
                CommandBase command = commands[commandIndex];
                if (command == null) continue;

                ScenarioSourceRange range = CreateRange(command.SourceLine, commandIndex, lines);
                switch (command)
                {
                    case CommandTextDialogue dialogue:
                        AddTextPlaceholders(analysis, dialogue.DialogueLine, range);
                        break;
                    case CommandSetVariable set:
                        AddAssignments(analysis, set.Assignments, range);
                        break;
                    case CommandTextInput input when !string.IsNullOrWhiteSpace(input.VariableKey):
                        analysis.VariableUsages.Add(new ScenarioVariableUsage
                        {
                            Key = input.VariableKey,
                            Type = VariableType.String,
                            Kind = ScenarioVariableUsageKind.Write,
                            Operation = VariableAssignmentOperation.Assign,
                            ValueKind = VariableValueKind.String,
                            Range = range,
                        });
                        break;
                    case CommandGoToBranch branch:
                        AddConditionReads(analysis, branch.Condition, range);
                        AddReference(analysis, branch.ScenarioIdIfTrue, "any", "goto", "true", range);
                        AddReference(analysis, branch.ScenarioIdIfFalse, "any", "goto", "false", range);
                        break;
                    case CommandGoToTextBranch branch:
                        AddConditionReads(analysis, branch.Condition, range);
                        AddReference(analysis, branch.ScenarioIdIfTrue, "text", "goto", "true", range);
                        AddReference(analysis, branch.ScenarioIdIfFalse, "text", "goto", "false", range);
                        break;
                    case CommandNestScenarioBranch branch:
                        AddConditionReads(analysis, branch.Condition, range);
                        AddReference(analysis, branch.ScenarioIdIfTrue, "so", "nest", "true", range);
                        AddReference(analysis, branch.ScenarioIdIfFalse, "so", "nest", "false", range);
                        break;
                    case CommandNestTextScenarioBranch branch:
                        AddConditionReads(analysis, branch.Condition, range);
                        AddReference(analysis, branch.ScenarioIdIfTrue, "text", "nest", "true", range);
                        AddReference(analysis, branch.ScenarioIdIfFalse, "text", "nest", "false", range);
                        break;
                    case CommandGoToScenario goTo:
                        AddReference(analysis, goTo.TargetScenarioId, "any", "goto", null, range);
                        break;
                    case CommandGoToTextScenario goTo:
                        AddReference(analysis, goTo.TargetTextScenarioId, "text", "goto", null, range);
                        break;
                    case CommandNestScenario nest:
                        AddReference(analysis, nest.TargetScenarioId, "so", "nest", null, range);
                        break;
                    case CommandNestTextScenario nest:
                        AddReference(analysis, nest.TargetTextScenarioId, "text", "nest", null, range);
                        break;
                    case CommandPlayTextScenario playText when playText.ScenarioAsset != null:
                        AddReference(analysis, Path.GetFileNameWithoutExtension(playText.ScenarioAsset.name), "text", "nest",
                            null, range);
                        break;
                    case CommandChoice choice:
                        AddChoices(analysis, choice, range);
                        break;
                }
            }
        }

        private static void AddChoices(ScenarioTextAnalysis analysis, CommandChoice choice, ScenarioSourceRange range)
        {
            if (choice.Choices == null) return;
            string edgeKind = choice.NestsTarget ? "nest" : "goto";
            for (int choiceIndex = 0; choiceIndex < choice.Choices.Count; choiceIndex++)
            {
                ChoiceEntry entry = choice.Choices[choiceIndex];
                if (entry == null) continue;
                AddTextPlaceholders(analysis, entry.Label, range);
                AddTextPlaceholders(analysis, entry.UnavailableReason, range);
                AddConditionReads(analysis, entry.AvailabilityCondition, range);
                AddAssignments(analysis, entry.Assignments, range);
                string kind = entry.TargetType == ScenarioTargetType.SoScenario ? "so" : "text";
                AddReference(analysis, entry.ResolvedTargetId, kind, edgeKind, entry.Label, range);
            }
        }

        private static void AddTextPlaceholders(ScenarioTextAnalysis analysis, string text, ScenarioSourceRange range)
        {
            if (!ScenarioPlaceholderText.ContainsBraces(text)) return;
            if (!ScenarioPlaceholderText.TryParse(text, out ScenarioPlaceholderText parsed, out _)) return;
            for (int index = 0; index < parsed.Expressions.Count; index++)
            {
                ScenarioExpression expression = parsed.Expressions[index];
                analysis.TextPlaceholders.Add(new ScenarioTextPlaceholderUsage { Expression = expression.Source, Range = range });
                AddExpressionReads(analysis, expression, range);
            }
        }

        private static void AddConditionReads(ScenarioTextAnalysis analysis, ConditionGroup group, ScenarioSourceRange range)
        {
            if (group != null && group.UsesExpression)
            {
                analysis.ConditionExpressions.Add(new ScenarioConditionExpressionUsage { Expression = group.Expression, Range = range });
                if (group.TryGetExpression(out ScenarioExpression expression, out _)) AddExpressionReads(analysis, expression, range);
                return;
            }

            if (group?.Conditions == null) return;
            for (int conditionIndex = 0; conditionIndex < group.Conditions.Count; conditionIndex++)
            {
                ScenarioCondition condition = group.Conditions[conditionIndex];
                if (condition == null || string.IsNullOrWhiteSpace(condition.VariableKey)) continue;
                analysis.VariableUsages.Add(new ScenarioVariableUsage
                {
                    Key = condition.VariableKey,
                    Kind = ScenarioVariableUsageKind.Read,
                    ComparesNumber = condition.Operator == ConditionOperator.GreaterThan ||
                                     condition.Operator == ConditionOperator.LessThan,
                    Range = range,
                });
            }
        }

        private static void AddAssignments(ScenarioTextAnalysis analysis, List<VariableAssignment> assignments,
            ScenarioSourceRange range)
        {
            if (assignments == null) return;
            for (int index = 0; index < assignments.Count; index++)
            {
                VariableAssignment assignment = assignments[index];
                if (assignment == null || string.IsNullOrWhiteSpace(assignment.VariableKey)) continue;
                bool isCopy = assignment.ValueKind == VariableValueKind.Variable;
                bool isExpression = assignment.ValueKind == VariableValueKind.Expression;
                if (isCopy && !string.IsNullOrWhiteSpace(assignment.Value))
                    analysis.VariableUsages.Add(new ScenarioVariableUsage
                    {
                        Key = assignment.Value,
                        Kind = ScenarioVariableUsageKind.Read,
                        Range = range,
                    });
                if (isExpression && assignment.TryGetExpression(out ScenarioExpression expression, out _))
                    AddExpressionReads(analysis, expression, range);
                analysis.VariableUsages.Add(new ScenarioVariableUsage
                {
                    Key = assignment.VariableKey,
                    Type = VariableAssignment.LiteralType(assignment.ValueKind) ?? default,
                    Kind = ScenarioVariableUsageKind.Write,
                    Operation = assignment.Operation,
                    ValueKind = assignment.ValueKind,
                    CopiedFromKey = isCopy ? assignment.Value : null,
                    Expression = isExpression ? assignment.Value : null,
                    Range = range,
                });
            }
        }

        private static void AddExpressionReads(ScenarioTextAnalysis analysis, ScenarioExpression expression, ScenarioSourceRange range)
        {
            for (int index = 0; index < expression.VariableKeys.Count; index++)
                analysis.VariableUsages.Add(new ScenarioVariableUsage
                {
                    Key = expression.VariableKeys[index],
                    Kind = ScenarioVariableUsageKind.Read,
                    Range = range,
                });
        }

        private static void AddReference(ScenarioTextAnalysis analysis, string targetId, string requiredKind,
            string edgeKind, string label, ScenarioSourceRange range)
        {
            analysis.References.Add(new ScenarioReferenceUsage
            {
                TargetId = targetId,
                RequiredKind = requiredKind,
                EdgeKind = edgeKind,
                Label = label,
                Range = range,
            });
        }

        private static ScenarioSourceRange CreateRange(int sourceLine, int commandIndex, string[] lines)
        {
            int line = sourceLine > 0 ? sourceLine : 0;
            int endColumn = 0;
            if (line > 0 && lines != null && line <= lines.Length)
            {
                endColumn = lines[line - 1].Length + 1;
            }

            return new ScenarioSourceRange
            {
                StartLine = line,
                StartColumn = line > 0 ? 1 : 0,
                EndLine = line,
                EndColumn = endColumn,
                CommandIndex = commandIndex,
            };
        }
    }
}