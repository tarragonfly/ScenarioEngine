using System;
using System.Globalization;

namespace ScenarioEngine
{
    [Serializable]
    public enum VariableType
    {
        Bool,
        Int,
        Float,
        String,
    }

    /// <summary>
    /// The one home for the four variable types: which type a value has, the default of a type, and how text arguments,
    /// test overrides and the Debug Panel read a typed value.
    /// </summary>
    public static class VariableTypes
    {
        /// <summary>The type of a boxed bool, int, float or string; null for anything else.</summary>
        public static VariableType? Of(object value)
        {
            switch (value)
            {
                case bool _: return VariableType.Bool;
                case int _: return VariableType.Int;
                case float _: return VariableType.Float;
                case string _: return VariableType.String;
                default: return null;
            }
        }

        /// <summary>The type a command field of this CLR type takes from text; null when text cannot fill it.</summary>
        public static VariableType? Of(Type type)
        {
            if (type == typeof(bool)) return VariableType.Bool;
            if (type == typeof(int)) return VariableType.Int;
            if (type == typeof(float)) return VariableType.Float;
            if (type == typeof(string)) return VariableType.String;
            return null;
        }

        /// <summary>The lower-case name writers see: bool, int, float or string.</summary>
        public static string Name(VariableType type)
        {
            return type.ToString().ToLowerInvariant();
        }

        public static object DefaultValue(VariableType type)
        {
            switch (type)
            {
                case VariableType.Bool: return false;
                case VariableType.Int: return 0;
                case VariableType.Float: return 0f;
                default: return string.Empty;
            }
        }

        /// <summary>
        /// Reads a typed value from text: true/false, yes/no, on/off, active/inactive or 1/0 for a bool,
        /// invariant-culture numbers, any text for a string.
        /// </summary>
        public static bool TryParseText(VariableType type, string text, out object value)
        {
            value = null;
            switch (type)
            {
                case VariableType.Bool:
                    if (!TryParseBool(text, out bool boolValue)) return false;
                    value = boolValue;
                    return true;
                case VariableType.Int:
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intValue)) return false;
                    value = intValue;
                    return true;
                case VariableType.Float:
                    if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float floatValue)) return false;
                    value = floatValue;
                    return true;
                default:
                    value = text ?? string.Empty;
                    return true;
            }
        }

        public static bool TryParseBool(string text, out bool value)
        {
            switch ((text ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "true": case "1": case "yes": case "on": case "active": value = true; return true;
                case "false": case "0": case "no": case "off": case "inactive": value = false; return true;
                default: value = false; return false;
            }
        }
    }
}