using System;
using System.Collections.Generic;
using System.Reflection;

namespace ScenarioEngine
{
    public enum ScenarioTextValueType
    {
        String,
        Bool,
        Int,
        Float,
        Enum,
        Condition,
        /// <summary>Semicolon-separated variable writes, for example HasMap=true; Gold-=10.</summary>
        Assignments,
        /// <summary>An expression that gives true or false, for example Gold >= 10 &amp;&amp; !HasMap.</summary>
        Expression,
    }

    public sealed class ScenarioTextArgumentDescriptor
    {
        private string[] _aliases = Array.Empty<string>();
        private string[] _enumValues = Array.Empty<string>();

        public string Name { get; }
        public string[] Aliases { get => _aliases; set => _aliases = value ?? Array.Empty<string>(); }
        public int Position { get; }
        public bool Required { get; }
        public string DefaultValue { get; }
        public ScenarioTextValueType ValueType { get; }
        public string[] EnumValues { get => _enumValues; set => _enumValues = value ?? Array.Empty<string>(); }
        public bool Quote { get; }
        public FieldInfo Field { get; set; }

        public ScenarioTextArgumentDescriptor(string name, int position, bool required, string defaultValue,
            ScenarioTextValueType valueType, bool quote)
        {
            Name = name;
            Position = position;
            Required = required;
            DefaultValue = defaultValue;
            ValueType = valueType;
            Quote = quote;
        }

        public bool Accepts(string name)
        {
            if (string.Equals(Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            for (int index = 0; index < Aliases.Length; index++)
            {
                if (string.Equals(Aliases[index], name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    public sealed class ScenarioTextCommandDescriptor
    {
        public Type CommandType { get; }
        public string Keyword { get; }
        public string[] Aliases { get; }
        public bool AllowExtraNamedArguments { get; }
        public bool AllowExtraPositionalArguments { get; }
        public IReadOnlyList<ScenarioTextArgumentDescriptor> Arguments { get; }
        public IReadOnlyList<string> UnsupportedFields { get; }
        public bool SupportsVisualEditing => UnsupportedFields.Count == 0;

        public ScenarioTextCommandDescriptor(Type commandType, string keyword,
            IEnumerable<ScenarioTextArgumentDescriptor> arguments, string[] aliases = null,
            bool allowExtraNamedArguments = false, bool allowExtraPositionalArguments = false,
            IEnumerable<string> unsupportedFields = null)
        {
            CommandType = commandType;
            Keyword = keyword;
            Aliases = aliases ?? Array.Empty<string>();
            AllowExtraNamedArguments = allowExtraNamedArguments;
            AllowExtraPositionalArguments = allowExtraPositionalArguments;
            Arguments = new List<ScenarioTextArgumentDescriptor>(arguments ?? Array.Empty<ScenarioTextArgumentDescriptor>());
            UnsupportedFields = new List<string>(unsupportedFields ?? Array.Empty<string>());
        }

        public ScenarioTextArgumentDescriptor FindArgument(string name)
        {
            for (int index = 0; index < Arguments.Count; index++)
            {
                if (Arguments[index].Accepts(name)) return Arguments[index];
            }
            return null;
        }

        public bool AcceptsKeyword(string keyword)
        {
            if (string.Equals(Keyword, keyword, StringComparison.OrdinalIgnoreCase)) return true;
            for (int index = 0; index < Aliases.Length; index++)
            {
                if (string.Equals(Aliases[index], keyword, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Marks a CommandBase subclass for automatic registration as a text scenario
    /// keyword handler. The keyword is the string used after '@' in .scn files.
    /// 
    /// Text fields must opt in with <see cref="ScenarioKeywordAliasAttribute"/>.
    /// Supported field types: string, bool, int, float.
    /// 
    /// Register a <see cref="ScenarioTextParser.KeywordHandler"/> for custom parsing logic
    /// instead of relying on reflection-based mapping.
    /// 
    /// Example: [ScenarioKeyword("anim")] on a class with fields TrackName and Loop
    /// supports: @anim Idle true  or  @anim track:Idle loop:true
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class ScenarioKeywordAttribute : Attribute
    {
        public string Keyword { get; }
        public string[] Aliases { get; set; } = Array.Empty<string>();
        /// <summary>Allows reflection-based handlers to ignore named arguments without a field binding.</summary>
        public bool AllowExtraNamedArguments { get; set; }
        /// <summary>Allows reflection-based handlers to ignore positional arguments after all fields are bound.</summary>
        public bool AllowExtraPositionalArguments { get; set; }

        public ScenarioKeywordAttribute(string keyword)
        {
            Keyword = keyword;
        }
    }
}