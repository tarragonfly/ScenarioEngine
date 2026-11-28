using System.Globalization;

namespace ScenarioEngine
{
    /// <summary>The kind of value an expression produced; Missing is a variable nobody set and nobody knows the type of.</summary>
    internal enum ExpressionValueKind
    {
        /// <summary>A variable with no value and no known type.</summary>
        Missing,
        Bool,
        Int,
        Float,
        String,
    }

    /// <summary>A Bool, Int, Float or String value produced while an expression is evaluated.</summary>
    internal readonly struct ExpressionValue
    {
        public readonly ExpressionValueKind Kind;
        public readonly bool Bool;
        public readonly int Int;
        public readonly float Float;
        public readonly string String;

        private ExpressionValue(ExpressionValueKind kind, bool boolValue, int intValue, float floatValue, string stringValue)
        {
            Kind = kind;
            Bool = boolValue;
            Int = intValue;
            Float = floatValue;
            String = stringValue;
        }

        public static readonly ExpressionValue Missing = default;
        public static ExpressionValue FromBool(bool value) => new ExpressionValue(ExpressionValueKind.Bool, value, 0, 0f, null);
        public static ExpressionValue FromInt(int value) => new ExpressionValue(ExpressionValueKind.Int, false, value, 0f, null);
        public static ExpressionValue FromFloat(float value) => new ExpressionValue(ExpressionValueKind.Float, false, 0, value, null);
        public static ExpressionValue FromString(string value) => new ExpressionValue(ExpressionValueKind.String, false, 0, 0f, value ?? string.Empty);

        public bool IsNumber => Kind == ExpressionValueKind.Int || Kind == ExpressionValueKind.Float;
        public float AsFloat => Kind == ExpressionValueKind.Int ? Int : Float;

        public static bool TryFromObject(object value, out ExpressionValue result)
        {
            switch (value)
            {
                case bool boolValue: result = FromBool(boolValue); return true;
                case int intValue: result = FromInt(intValue); return true;
                case float floatValue: result = FromFloat(floatValue); return true;
                case string stringValue: result = FromString(stringValue); return true;
                default: result = Missing; return false;
            }
        }

        public static ExpressionValue DefaultOf(ExpressionValueKind kind)
        {
            switch (kind)
            {
                case ExpressionValueKind.Bool: return FromBool(false);
                case ExpressionValueKind.Float: return FromFloat(0f);
                case ExpressionValueKind.String: return FromString(string.Empty);
                default: return FromInt(0);
            }
        }

        public static ExpressionValue DefaultOf(VariableType type)
        {
            switch (type)
            {
                case VariableType.Bool: return FromBool(false);
                case VariableType.Float: return FromFloat(0f);
                case VariableType.String: return FromString(string.Empty);
                default: return FromInt(0);
            }
        }

        public object ToObject()
        {
            switch (Kind)
            {
                case ExpressionValueKind.Bool: return Bool;
                case ExpressionValueKind.Int: return Int;
                case ExpressionValueKind.Float: return Float;
                case ExpressionValueKind.String: return String;
                default: return null;
            }
        }

        public string Describe()
        {
            switch (Kind)
            {
                case ExpressionValueKind.Bool: return Bool ? "true" : "false";
                case ExpressionValueKind.Int: return Int.ToString(CultureInfo.InvariantCulture);
                case ExpressionValueKind.Float: return Float.ToString(CultureInfo.InvariantCulture);
                case ExpressionValueKind.String: return "'" + String + "'";
                default: return "nothing";
            }
        }
    }

    /// <summary>Type names for error messages, plus the rules for missing values and for combining number types.</summary>
    internal static class ExpressionTypeRules
    {
        /// <summary>A variable nobody has set and nobody knows the type of takes the default of the other side's type.</summary>
        internal static void FillMissing(ref ExpressionValue left, ref ExpressionValue right, ExpressionValueKind fallback)
        {
            if (left.Kind == ExpressionValueKind.Missing && right.Kind == ExpressionValueKind.Missing)
            {
                left = ExpressionValue.DefaultOf(fallback);
                right = left;
            }
            else if (left.Kind == ExpressionValueKind.Missing) left = ExpressionValue.DefaultOf(right.Kind);
            else if (right.Kind == ExpressionValueKind.Missing) right = ExpressionValue.DefaultOf(left.Kind);
        }

        internal static string TypeName(ExpressionValueKind kind) => kind == ExpressionValueKind.Missing ? "nothing" : kind.ToString();

        internal static string TypeName(VariableType? type) => type?.ToString() ?? "unknown";

        internal static bool IsNumberType(VariableType? type) => type == null || type == VariableType.Int || type == VariableType.Float;

        /// <summary>Int when both are Int, Float when either is Float; unknown sides take the other side's type.</summary>
        internal static VariableType? CombineNumberTypes(VariableType? left, VariableType? right)
        {
            if (left == null) return right;
            if (right == null) return left;
            return left == VariableType.Int && right == VariableType.Int ? VariableType.Int : VariableType.Float;
        }
    }
}