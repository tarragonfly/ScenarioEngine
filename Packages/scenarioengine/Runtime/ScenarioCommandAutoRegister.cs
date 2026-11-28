using System;
using System.Collections.Generic;
using System.Reflection;

using UnityEngine;
using UnityEngine.Assemblies;

using static ScenarioEngine.ScenarioParseDiagnostics;

namespace ScenarioEngine
{
    /// <summary>
    /// Scans all loaded assemblies for CommandBase subclasses decorated with
    /// [ScenarioKeyword] and auto-registers them with ScenarioTextParser.
    /// 
    /// Runs at runtime via RuntimeInitializeOnLoadMethod. The editor-side
    /// ScenarioCommandDiscovery handles InitializeOnLoad for edit-time coverage.
    /// </summary>
    public static class ScenarioCommandAutoRegister
    {
        private static bool s_registered;

        // SubsystemRegistration fires before BeforeSceneLoad on every play-mode
        // entry, including when "Disable Domain Reload" is active. Without this
        // reset, s_registered stays true from the previous session and Register()
        // becomes a permanent no-op.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_registered = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Register()
        {
            if (s_registered) return;
            s_registered = true;
            RegisterKeywordsFromAllAssemblies();
        }

        public static void RegisterKeywordsFromAllAssemblies()
        {
            foreach (Assembly assembly in CurrentAssemblies.GetLoadedAssemblies())
            {
                if (IsEngineOrLibraryAssembly(assembly.GetName().Name)) continue;
                RegisterKeywordsFromAssembly(assembly);
            }
        }

        private static readonly string[] s_engineAndLibraryPrefixes =
        {
            "Unity", "System", "Mono", "mscorlib", "netstandard", "Newtonsoft",
        };

        /// <summary>Unity, .NET and plugin assemblies never declare scenario commands, so they are not scanned.</summary>
        private static bool IsEngineOrLibraryAssembly(string asmName)
        {
            foreach (string prefix in s_engineAndLibraryPrefixes)
                if (asmName.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        private static void RegisterKeywordsFromAssembly(Assembly assembly)
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types; }

            if (types == null) return;

            for (int i = 0; i < types.Length; i++)
            {
                Type type = types[i];
                if (type == null || type.IsAbstract || !type.IsSubclassOf(typeof(CommandBase)))
                    continue;

                ScenarioKeywordAttribute keywordAttr = type.GetCustomAttribute<ScenarioKeywordAttribute>();
                if (keywordAttr == null) continue;

                RegisterKeywordForType(type, keywordAttr);
            }
        }

        internal static void RegisterKeywordForType(Type commandType, ScenarioKeywordAttribute keywordAttribute)
        {
            FieldInfo[] fields = commandType.GetFields(BindingFlags.Public | BindingFlags.Instance);
            List<ScenarioTextArgumentDescriptor> arguments = new List<ScenarioTextArgumentDescriptor>();
            List<string> unsupportedFields = new List<string>();
            object defaults = Activator.CreateInstance(commandType);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo f = fields[i];
                if (f.IsNotSerialized) continue;
                ScenarioKeywordAliasAttribute aliasAttr = f.GetCustomAttribute<ScenarioKeywordAliasAttribute>();
                if (aliasAttr == null || VariableTypes.Of(f.FieldType) == null)
                {
                    unsupportedFields.Add(f.Name);
                    continue;
                }

                arguments.Add(new ScenarioTextArgumentDescriptor(aliasAttr.Alias, aliasAttr.Order, aliasAttr.Required,
                    FormatDefaultValue(f.GetValue(defaults), f.FieldType), GetValueType(f.FieldType),
                    aliasAttr.Quote || f.FieldType == typeof(string))
                {
                    Field = f,
                    Aliases = aliasAttr.AcceptedAliases,
                });
            }

            arguments.Sort((left, right) => left.Position.CompareTo(right.Position));
            ScenarioTextCommandDescriptor descriptor = new ScenarioTextCommandDescriptor(commandType, keywordAttribute.Keyword,
                arguments, keywordAttribute.Aliases, keywordAttribute.AllowExtraNamedArguments,
                keywordAttribute.AllowExtraPositionalArguments, unsupportedFields);
            KeywordArgumentBinder binder = new KeywordArgumentBinder(descriptor);
            ScenarioTextParser.RegisterKeyword(descriptor, binder.CreateCommand);
        }

        /// <summary>
        /// Text handler for one [ScenarioKeyword] command: creates the command and writes the line's named and
        /// positional arguments into the fields its descriptor lists. Unknown names and surplus positional values
        /// were already rejected by ValidateArguments before this runs.
        /// </summary>
        private sealed class KeywordArgumentBinder
        {
            private readonly ScenarioTextCommandDescriptor _descriptor;

            public KeywordArgumentBinder(ScenarioTextCommandDescriptor descriptor)
            {
                _descriptor = descriptor;
            }

            public CommandBase CreateCommand(Dictionary<string, string> named, List<string> positional, int lineNum,
                List<string> errors)
            {
                CommandBase instance;
                try { instance = (CommandBase)Activator.CreateInstance(_descriptor.CommandType); }
                catch (Exception ex)
                {
                    return Fail<CommandBase>(errors, lineNum, $"Failed to create {_descriptor.CommandType.Name}: {ex.Message}");
                }

                HashSet<FieldInfo> assignedFields = new HashSet<FieldInfo>();
                bool hasErrors = !TryAssignNamedArguments(instance, named, assignedFields, lineNum, errors);
                hasErrors |= !TryAssignPositionalArguments(instance, positional, assignedFields, lineNum, errors);
                hasErrors |= !CheckRequiredArguments(assignedFields, lineNum, errors);
                return hasErrors ? null : instance;
            }

            private bool TryAssignNamedArguments(CommandBase instance, Dictionary<string, string> named,
                HashSet<FieldInfo> assignedFields, int lineNum, List<string> errors)
            {
                bool succeeded = true;
                foreach (KeyValuePair<string, string> kvp in named)
                {
                    ScenarioTextArgumentDescriptor argument = _descriptor.FindArgument(kvp.Key);
                    if (argument == null) continue;
                    if (SetFieldFromString(instance, argument.Field, kvp.Value, lineNum, errors)) assignedFields.Add(argument.Field);
                    else succeeded = false;
                }
                return succeeded;
            }

            private bool TryAssignPositionalArguments(CommandBase instance, List<string> positional,
                HashSet<FieldInfo> assignedFields, int lineNum, List<string> errors)
            {
                bool succeeded = true;
                int posIndex = 0;
                for (int i = 0; i < _descriptor.Arguments.Count && posIndex < positional.Count; i++)
                {
                    FieldInfo field = _descriptor.Arguments[i].Field;
                    if (assignedFields.Contains(field)) continue;
                    if (SetFieldFromString(instance, field, positional[posIndex], lineNum, errors)) assignedFields.Add(field);
                    else succeeded = false;
                    posIndex++;
                }
                return succeeded;
            }

            private bool CheckRequiredArguments(HashSet<FieldInfo> assignedFields, int lineNum, List<string> errors)
            {
                bool allPresent = true;
                for (int argumentIndex = 0; argumentIndex < _descriptor.Arguments.Count; argumentIndex++)
                {
                    ScenarioTextArgumentDescriptor argument = _descriptor.Arguments[argumentIndex];
                    if (!argument.Required || assignedFields.Contains(argument.Field)) continue;
                    allPresent = Fail(errors, lineNum, $"@{_descriptor.Keyword} requires argument '{argument.Name}'.");
                }
                return allPresent;
            }
        }

        private static bool SetFieldFromString(object instance, FieldInfo field, string value, int lineNum, List<string> errors)
        {
            VariableType? type = VariableTypes.Of(field.FieldType);
            if (type == null) return Fail(errors, lineNum, $"Unsupported field type '{field.FieldType.Name}' on field '{field.Name}'.");
            if (!VariableTypes.TryParseText(type.Value, value, out object parsed))
                return Fail(errors, lineNum, $"Could not parse '{value}' as {VariableTypes.Name(type.Value)} for field '{field.Name}'.");
            field.SetValue(instance, parsed);
            return true;
        }

        private static ScenarioTextValueType GetValueType(Type type)
        {
            if (type == typeof(bool)) return ScenarioTextValueType.Bool;
            if (type == typeof(int)) return ScenarioTextValueType.Int;
            if (type == typeof(float)) return ScenarioTextValueType.Float;
            return ScenarioTextValueType.String;
        }

        private static string FormatDefaultValue(object value, Type type)
        {
            if (value == null) return string.Empty;
            if (type == typeof(bool)) return ((bool)value).ToString().ToLowerInvariant();
            if (type == typeof(float))
                return ((float)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return value.ToString();
        }
    }
}