using System;
using System.Collections.Generic;
using System.Reflection;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    public sealed class ScenarioTextArgumentDescriptor
    {
        public string Name;
        public string[] Aliases;
        public FieldInfo Field;
        public int Order;
        public bool Required;
        public string DefaultValue;
        public ScenarioTextValueType ValueType;
        public string[] EnumValues;
        public bool Quote;
    }

    public sealed class ScenarioCommandDescriptor
    {
        public Type Type;
        public string MenuPath;
        public string Keyword;
        public string[] Aliases = Array.Empty<string>();
        public readonly List<ScenarioTextArgumentDescriptor> TextArguments = new List<ScenarioTextArgumentDescriptor>();
        public readonly List<string> UnsupportedTextFields = new List<string>();
        public bool AllowExtraNamedArguments;
        public bool AllowExtraPositionalArguments;

        public bool SupportsText => !string.IsNullOrWhiteSpace(Keyword);
        public bool SupportsVisualTextEditing => SupportsText && UnsupportedTextFields.Count == 0;
    }

    /// <summary>
    /// Shared descriptor catalog for visual command creation, text completion, and
    /// safe text serialization. Project commands opt in with existing attributes.
    /// </summary>
    public static class ScenarioCommandCatalog
    {
        private static readonly List<ScenarioCommandDescriptor> s_descriptors = BuildDescriptors();

        public static IReadOnlyList<ScenarioCommandDescriptor> Descriptors => s_descriptors;

        public static bool TryGetDescriptor(Type type, out ScenarioCommandDescriptor descriptor)
        {
            descriptor = s_descriptors.Find(candidate => candidate.Type == type);
            return descriptor != null;
        }

        private static List<ScenarioCommandDescriptor> BuildDescriptors()
        {
            ScenarioCommandAutoRegister.RegisterKeywordsFromAllAssemblies();
            List<ScenarioCommandDescriptor> descriptors = new List<ScenarioCommandDescriptor>();
            AddCoreDescriptors(descriptors);
            foreach (Type type in TypeCache.GetTypesDerivedFrom<CommandBase>())
                AddProjectCommandType(descriptors, type);

            descriptors.Sort(static (left, right) => string.Compare(left.MenuPath, right.MenuPath,
                StringComparison.OrdinalIgnoreCase));
            return descriptors;
        }

        private static void AddProjectCommandType(List<ScenarioCommandDescriptor> descriptors, Type type)
        {
            if (type.IsAbstract) return;
            ScenarioCommandAttribute commandAttribute = type.GetCustomAttribute<ScenarioCommandAttribute>();
            ScenarioKeywordAttribute keywordAttribute = type.GetCustomAttribute<ScenarioKeywordAttribute>();
            if (commandAttribute == null && keywordAttribute == null) return;
            if (descriptors.Exists(existing => existing.Type == type)) return;

            ScenarioCommandDescriptor descriptor = new ScenarioCommandDescriptor
            {
                Type = type,
                MenuPath = commandAttribute?.MenuPath ?? $"Project/{type.Name}",
                Keyword = keywordAttribute?.Keyword,
            };
            AddTextArguments(descriptor);
            descriptors.Add(descriptor);
        }

        private static void AddCoreDescriptors(List<ScenarioCommandDescriptor> descriptors)
        {
            AddCore(descriptors, typeof(CommandTextDialogue), "Dialogue/Text Dialogue", "dialogue");
            AddCore(descriptors, typeof(CommandPlayTextScenario), "Dialogue/Play Text Scenario", null);
            AddCore(descriptors, typeof(CommandDelay), "Actions/Delay", "delay");
            AddCore(descriptors, typeof(CommandSetGameObject), "Actions/Set GameObject", "setgo");
            AddCore(descriptors, typeof(CommandSetVariable), "Actions/Set Variable", "set");
            AddCore(descriptors, typeof(CommandLog), "Actions/Log", "log");
            AddCore(descriptors, typeof(CommandGoToScenario), "Flow/Go To Scenario", null);
            AddCore(descriptors, typeof(CommandGoToBranch), "Flow/Go To Scenario Branch", null);
            AddCore(descriptors, typeof(CommandNestScenario), "Flow/Nest Scenario", null);
            AddCore(descriptors, typeof(CommandNestScenarioBranch), "Flow/Nest Scenario Branch", null);
            AddCore(descriptors, typeof(CommandGoToTextScenario), "Flow/Go To Text Scenario", "goto");
            AddCore(descriptors, typeof(CommandGoToTextBranch), "Flow/Go To Text Scenario Branch", "branch");
            AddCore(descriptors, typeof(CommandNestTextScenario), "Flow/Nest Text Scenario", "nest");
            AddCore(descriptors, typeof(CommandNestTextScenarioBranch), "Flow/Nest Text Scenario Branch", "nestbranch");
            AddCore(descriptors, typeof(CommandChoice), "Flow/Choice", "choice");
        }

        private static void AddCore(List<ScenarioCommandDescriptor> descriptors, Type type, string menuPath, string keyword)
        {
            ScenarioCommandDescriptor descriptor = new ScenarioCommandDescriptor
            {
                Type = type,
                MenuPath = menuPath,
                Keyword = keyword,
            };
            AddTextArguments(descriptor);
            descriptors.Add(descriptor);
        }

        internal static void AddTextArguments(ScenarioCommandDescriptor descriptor)
        {
            if (!descriptor.SupportsText) return;
            ScenarioTextCommandDescriptor runtimeDescriptor = null;
            IReadOnlyList<ScenarioTextCommandDescriptor> runtimeDescriptors = ScenarioTextParser.CommandDescriptors;
            for (int descriptorIndex = 0; descriptorIndex < runtimeDescriptors.Count; descriptorIndex++)
            {
                if (runtimeDescriptors[descriptorIndex].CommandType != descriptor.Type) continue;
                runtimeDescriptor = runtimeDescriptors[descriptorIndex];
                break;
            }
            if (runtimeDescriptor == null) return;

            descriptor.Keyword = runtimeDescriptor.Keyword;
            descriptor.Aliases = runtimeDescriptor.Aliases;
            descriptor.AllowExtraNamedArguments = runtimeDescriptor.AllowExtraNamedArguments;
            descriptor.AllowExtraPositionalArguments = runtimeDescriptor.AllowExtraPositionalArguments;
            for (int argumentIndex = 0; argumentIndex < runtimeDescriptor.Arguments.Count; argumentIndex++)
            {
                ScenarioEngine.ScenarioTextArgumentDescriptor argument =
                    runtimeDescriptor.Arguments[argumentIndex];
                descriptor.TextArguments.Add(new ScenarioTextArgumentDescriptor
                {
                    Name = argument.Name,
                    Aliases = argument.Aliases,
                    Field = argument.Field,
                    Order = argument.Position,
                    Required = argument.Required,
                    DefaultValue = argument.DefaultValue,
                    ValueType = argument.ValueType,
                    EnumValues = argument.EnumValues,
                    Quote = argument.Quote,
                });
            }
            for (int fieldIndex = 0; fieldIndex < runtimeDescriptor.UnsupportedFields.Count; fieldIndex++)
                descriptor.UnsupportedTextFields.Add(runtimeDescriptor.UnsupportedFields[fieldIndex]);

            descriptor.TextArguments.Sort(static (left, right) => left.Order.CompareTo(right.Order));
        }
    }
}