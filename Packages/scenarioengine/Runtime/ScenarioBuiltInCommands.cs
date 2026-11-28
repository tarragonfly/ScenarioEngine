using System;
using System.Collections.Generic;

namespace ScenarioEngine
{
    /// <summary>Lists the built-in @ commands and their arguments.</summary>
    internal static class ScenarioBuiltInCommands
    {
        // ScenarioTextParser builds this table once into a static field, so moving the enum value arrays
        // to static readonly fields would save nothing.
#pragma warning disable TF8100
        internal static List<ScenarioTextCommandDescriptor> BuildCommandDescriptors()
        {
            return new List<ScenarioTextCommandDescriptor>
        {
            Command(typeof(CommandTextDialogue), "dialogue",
                Argument("speaker", 0, true, null, ScenarioTextValueType.String, true),
                Argument("text", 1, true, null, ScenarioTextValueType.String, true),
                Argument("id", 2, false, null, ScenarioTextValueType.String, true)),
            Command(typeof(CommandDelay), "delay",
                Argument("time", 0, false, "1", ScenarioTextValueType.Float, false)),
            Command(typeof(CommandGoToTextScenario), "goto",
                Argument("scenario", 0, true, null, ScenarioTextValueType.String, true)),
            Command(typeof(CommandNestTextScenario), "nest",
                Argument("scenario", 0, true, null, ScenarioTextValueType.String, true)),
            // The whole line after @set is one assignment list (see TryParseAssignments), so it has no named arguments.
            new ScenarioTextCommandDescriptor(typeof(CommandSetVariable), "set",
                Array.Empty<ScenarioTextArgumentDescriptor>(), allowExtraPositionalArguments: true),
            Command(typeof(CommandGoToTextBranch), "branch", BranchArguments()),
            Command(typeof(CommandNestTextScenarioBranch), "nestbranch", BranchArguments()),
            Command(typeof(CommandSetGameObject), "setgo",
                Argument("name", 0, true, null, ScenarioTextValueType.String, true),
                Argument("active", 1, false, "true", ScenarioTextValueType.Bool, false)),
            new ScenarioTextCommandDescriptor(typeof(CommandLog), "log", new[]
            {
                Argument("msg", 0, false, string.Empty, ScenarioTextValueType.String, true),
            }, allowExtraPositionalArguments: true),
            Command(typeof(CommandChoice), "choice",
                Argument("id", 0, false, string.Empty, ScenarioTextValueType.String, true),
                Argument("label", 1, true, null, ScenarioTextValueType.String, true),
                Argument("target", 2, true, null, ScenarioTextValueType.String, true),
                Argument("targettype", -1, false, "TextScenario", ScenarioTextValueType.Enum, false,
                    ScenarioConditionTextParser.TargetTypeWords),
                Argument("if", -1, false, string.Empty, ScenarioTextValueType.Expression, true),
                Argument("condition", -1, false, string.Empty, ScenarioTextValueType.Condition, true),
                Argument("logic", -1, false, "All", ScenarioTextValueType.Enum, false, ScenarioConditionTextParser.LogicWords),
                Argument("unavailable", -1, false, "Disabled", ScenarioTextValueType.Enum, false,
                    new[] {"Hidden", "Disabled"}),
                Argument("reason", -1, false, string.Empty, ScenarioTextValueType.String, true),
                Argument("set", -1, false, string.Empty, ScenarioTextValueType.Assignments, true)),
        };
        }

        private static ScenarioTextArgumentDescriptor[] BranchArguments()
        {
            return new[]
            {
            // Either if: or condition: is required; the parser checks that, so neither is marked required here.
            Argument("if", -1, false, string.Empty, ScenarioTextValueType.Expression, true),
            Argument("condition", 0, false, null, ScenarioTextValueType.Condition, true),
            Argument("logic", 1, false, "All", ScenarioTextValueType.Enum, false, ScenarioConditionTextParser.LogicWords),
            Argument("true", 2, false, string.Empty, ScenarioTextValueType.String, true),
            Argument("false", 3, false, string.Empty, ScenarioTextValueType.String, true),
            Argument("targettype", -1, false, "TextScenario", ScenarioTextValueType.Enum, false,
                ScenarioConditionTextParser.TargetTypeWords),
        };
        }

#pragma warning restore TF8100

        private static ScenarioTextCommandDescriptor Command(Type type, string keyword,
            params ScenarioTextArgumentDescriptor[] arguments)
        {
            return new ScenarioTextCommandDescriptor(type, keyword, arguments);
        }

        private static ScenarioTextArgumentDescriptor Argument(string name, int position, bool required,
            string defaultValue, ScenarioTextValueType valueType, bool quote, string[] enumValues = null)
        {
            return new ScenarioTextArgumentDescriptor(name, position, required, defaultValue, valueType, quote)
            {
                EnumValues = enumValues,
            };
        }
    }
}