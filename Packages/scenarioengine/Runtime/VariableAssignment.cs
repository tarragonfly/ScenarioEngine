using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using ScenarioEngine.Inspector;

namespace ScenarioEngine
{
    public enum VariableAssignmentOperation
    {
        /// <summary>Key=Value</summary>
        Assign,
        /// <summary>Key?=Value: writes only when the variable has no value yet.</summary>
        AssignIfUnset,
        /// <summary>Key+=Number (Key++ is stored as +=1).</summary>
        Add,
        /// <summary>Key-=Number (Key-- is stored as -=1).</summary>
        Subtract,
    }

    /// <summary>What <see cref="VariableAssignment.Value"/> holds: a literal of one type, another variable's key, or a calculation.</summary>
    public enum VariableValueKind
    {
        Bool,
        Int,
        Float,
        String,
        Variable,
        /// <summary>Expression text such as Gold - Price * 2, evaluated when the assignment runs.</summary>
        Expression,
    }

    /// <summary>
    /// One variable write from @set or a choice's set: list, such as Gold-=10 or Route='market'.
    /// Lists are validated as a whole before any value is written.
    /// </summary>
    [Serializable]
    public class VariableAssignment
    {
        [Row("Row", Width = 0.35f), HideLabel]
        public string VariableKey;

        [Row("Row", Width = 0.2f), HideLabel]
        public VariableAssignmentOperation Operation;

        [Row("Row", Width = 0.15f), HideLabel]
        public VariableValueKind ValueKind;

        /// <summary>Invariant literal text (unquoted for strings), the source key when copying a variable, or expression text.</summary>
        [Row("Row"), HideLabel]
        public string Value;

        // Parsed once per source text; an Inspector edit changes Value and so reparses.
        [NonSerialized] private ScenarioExpression _expression;
        [NonSerialized] private string _expressionSource;

        public override string ToString() => Format(this);

        /// <summary>
        /// Applies every assignment in order. Later assignments see earlier ones from the same list.
        /// Nothing is written when any assignment fails.
        /// </summary>
        /// <param name="getDeclaredType">Declared or inferred type for a key, or null when the project does not know it.</param>
        /// <param name="random">Generator for random(); its state is put back when the list fails, so a failed list draws nothing.</param>
        public static bool TryApplyAll(ScenarioBlackboard blackboard, IReadOnlyList<VariableAssignment> assignments,
            Func<string, VariableType?> getDeclaredType, out string error, ScenarioRandom random = null)
        {
            error = null;
            if (assignments == null || assignments.Count == 0) return true;
            if (blackboard == null)
            {
                error = "No blackboard is available.";
                return false;
            }

            uint randomStateBefore = random?.State ?? 0u;
            Dictionary<string, object> pendingValues = new Dictionary<string, object>(StringComparer.Ordinal);
            ScenarioExpressionInputs inputs = new ScenarioExpressionInputs
            {
                Blackboard = blackboard,
                PendingValues = pendingValues,
                GetDeclaredType = getDeclaredType,
                Random = random,
            };
            List<string> writeOrder = new List<string>();
            if (!TryCalculateAll(inputs, pendingValues, assignments, writeOrder, out error))
            {
                if (random != null) random.State = randomStateBefore;
                return false;
            }

            WritePendingValues(blackboard, pendingValues, writeOrder);
            return true;
        }

        /// <summary>Works out every assignment's new value into <paramref name="pendingValues"/> before anything is written.</summary>
        private static bool TryCalculateAll(ScenarioExpressionInputs inputs, Dictionary<string, object> pendingValues,
            IReadOnlyList<VariableAssignment> assignments, List<string> writeOrder, out string error)
        {
            error = null;
            for (int index = 0; index < assignments.Count; index++)
            {
                VariableAssignment assignment = assignments[index];
                if (assignment == null || string.IsNullOrWhiteSpace(assignment.VariableKey))
                {
                    error = $"Assignment {index + 1} has no variable name.";
                    return false;
                }

                if (!TryCalculate(inputs, pendingValues, assignment, out object value, out error)) return false;
                if (value == null) continue;
                if (!pendingValues.ContainsKey(assignment.VariableKey)) writeOrder.Add(assignment.VariableKey);
                pendingValues[assignment.VariableKey] = value;
            }

            return true;
        }

        private static void WritePendingValues(ScenarioBlackboard blackboard, Dictionary<string, object> pendingValues,
            List<string> writeOrder)
        {
            for (int index = 0; index < writeOrder.Count; index++)
                blackboard.Set(writeOrder[index], pendingValues[writeOrder[index]]);
        }

        /// <summary>Returns the new value, or null when ?= finds an existing value and nothing should be written.</summary>
        private static bool TryCalculate(ScenarioExpressionInputs inputs, Dictionary<string, object> pendingValues,
            VariableAssignment assignment, out object value, out string error)
        {
            value = null;
            error = null;
            string key = assignment.VariableKey;
            bool hasCurrent = TryGetCurrent(inputs.Blackboard, pendingValues, key, out object current);
            VariableType? targetType = inputs.GetDeclaredType?.Invoke(key) ?? VariableTypes.Of(current);

            if (assignment.Operation == VariableAssignmentOperation.AssignIfUnset && hasCurrent) return true;
            if (!TryReadValue(inputs, pendingValues, assignment, out object assigned, out error)) return false;

            if (assignment.Operation == VariableAssignmentOperation.Add ||
                assignment.Operation == VariableAssignmentOperation.Subtract)
                return TryCalculateArithmetic(assignment, current, assigned, targetType, out value, out error);

            if (targetType == null)
            {
                value = assigned;
                return true;
            }

            if (!TryConvert(assigned, targetType.Value, out value))
            {
                error = $"'{key}' is {targetType.Value}; cannot assign {VariableTypes.Of(assigned)} value '{assigned}'.";
                return false;
            }

            return true;
        }

        /// <summary>The right-hand side's value: a literal, another variable's value, or an evaluated expression.</summary>
        private static bool TryReadValue(ScenarioExpressionInputs inputs, Dictionary<string, object> pendingValues,
            VariableAssignment assignment, out object value, out string error)
        {
            error = null;
            bool isArithmetic = assignment.Operation == VariableAssignmentOperation.Add ||
                                assignment.Operation == VariableAssignmentOperation.Subtract;
            switch (assignment.ValueKind)
            {
                case VariableValueKind.Variable:
                    return TryReadCopiedVariable(inputs, pendingValues, assignment, isArithmetic, out value, out error);
                case VariableValueKind.Expression:
                    return TryEvaluateExpressionValue(inputs, assignment, isArithmetic, out value, out error);
                default:
                    if (TryParseLiteral(assignment.ValueKind, assignment.Value, out value)) return true;
                    error = $"'{assignment.Value}' is not a valid {assignment.ValueKind} value for '{assignment.VariableKey}'.";
                    return false;
            }
        }

        /// <summary>Reads the source variable's value for a Key=OtherKey assignment.</summary>
        private static bool TryReadCopiedVariable(ScenarioExpressionInputs inputs, Dictionary<string, object> pendingValues,
            VariableAssignment assignment, bool isArithmetic, out object value, out string error)
        {
            error = null;
            string sourceKey = assignment.Value;
            if (TryGetCurrent(inputs.Blackboard, pendingValues, sourceKey, out value)) return true;
            VariableType? sourceType = inputs.GetDeclaredType?.Invoke(sourceKey);
            if (sourceType != null)
            {
                value = VariableTypes.DefaultValue(sourceType.Value);
                return true;
            }

            // Adding a variable nobody set reads it as 0, like conditions do.
            if (isArithmetic)
            {
                value = 0;
                return true;
            }

            error = $"Cannot copy '{sourceKey}' into '{assignment.VariableKey}': '{sourceKey}' has no value and its type is unknown.";
            return false;
        }

        /// <summary>Evaluates an assignment's expression text, such as Gold - Price * 2.</summary>
        private static bool TryEvaluateExpressionValue(ScenarioExpressionInputs inputs, VariableAssignment assignment,
            bool isArithmetic, out object value, out string error)
        {
            value = null;
            string key = assignment.VariableKey;
            if (!assignment.TryGetExpression(out ScenarioExpression expression, out error))
            {
                error = $"'{key}': {error}";
                return false;
            }

            if (!expression.TryEvaluate(inputs, out value, out error))
            {
                error = $"'{key}={expression.Source}': {error}";
                return false;
            }

            if (value != null) return true;
            if (isArithmetic)
            {
                value = 0;
                return true;
            }

            error = $"Cannot work out a value for '{key}' from '{expression.Source}': it only reads variables that have no value and no known type.";
            return false;
        }

        /// <summary>
        /// The parsed expression for an <see cref="VariableValueKind.Expression"/> assignment, cached until
        /// <see cref="Value"/> changes. False with a message when the text does not parse.
        /// </summary>
        public bool TryGetExpression(out ScenarioExpression expression, out string error)
        {
            error = null;
            if (_expression != null && string.Equals(_expressionSource, Value, StringComparison.Ordinal))
            {
                expression = _expression;
                return true;
            }

            if (!ScenarioExpression.TryParse(Value, out expression, out ScenarioExpressionError parseError))
            {
                error = $"'{Value}' is not a valid expression: {parseError.Message}";
                return false;
            }

            _expression = expression;
            _expressionSource = Value;
            return true;
        }

        private static bool TryCalculateArithmetic(VariableAssignment assignment, object current, object amount,
            VariableType? targetType, out object value, out string error)
        {
            value = null;
            error = null;
            string key = assignment.VariableKey;
            string symbol = assignment.Operation == VariableAssignmentOperation.Add ? "+=" : "-=";
            if (amount is not int && amount is not float)
            {
                error = $"'{key}{symbol}' needs a number, not {VariableTypes.Of(amount)} value '{amount}'.";
                return false;
            }

            VariableType type = targetType ?? (amount is float ? VariableType.Float : VariableType.Int);
            if (type == VariableType.Int) return TryCalculateIntArithmetic(assignment, current, amount, symbol, out value, out error);
            if (type == VariableType.Float) return TryCalculateFloatArithmetic(assignment, current, amount, symbol, out value, out error);
            error = $"'{key}' is {type}; '{symbol}' needs an Int or Float variable.";
            return false;
        }

        private static bool TryCalculateIntArithmetic(VariableAssignment assignment, object current, object amount,
            string symbol, out object value, out string error)
        {
            value = null;
            error = null;
            string key = assignment.VariableKey;
            if (amount is not int intAmount)
            {
                error = $"'{key}' is Int; cannot add the decimal number '{amount}'.";
                return false;
            }

            if (current != null && current is not int)
            {
                error = $"'{key}' holds {VariableTypes.Of(current)} value '{current}', not a number.";
                return false;
            }

            int start = current is int intCurrent ? intCurrent : 0;
            try
            {
                value = checked(assignment.Operation == VariableAssignmentOperation.Add ? start + intAmount : start - intAmount);
            }
            catch (OverflowException)
            {
                error = $"'{key}{symbol}{amount}' is outside the Int range (current value {start}).";
                return false;
            }

            return true;
        }

        private static bool TryCalculateFloatArithmetic(VariableAssignment assignment, object current, object amount,
            string symbol, out object value, out string error)
        {
            value = null;
            error = null;
            string key = assignment.VariableKey;
            if (current != null && current is not int && current is not float)
            {
                error = $"'{key}' holds {VariableTypes.Of(current)} value '{current}', not a number.";
                return false;
            }

            float startFloat;
            if (current is int currentInt) startFloat = currentInt;
            else if (current is float currentFloat) startFloat = currentFloat;
            else startFloat = 0f;

            float floatAmount = amount is int amountInt ? amountInt : (float)amount;
            float result = assignment.Operation == VariableAssignmentOperation.Add ? startFloat + floatAmount : startFloat - floatAmount;
            if (float.IsInfinity(result) || float.IsNaN(result))
            {
                error = $"'{key}{symbol}{amount}' is too large for a number (current value {startFloat}).";
                return false;
            }

            value = result;
            return true;
        }

        private static bool TryGetCurrent(ScenarioBlackboard blackboard, Dictionary<string, object> pendingValues,
            string key, out object value)
        {
            if (pendingValues.TryGetValue(key, out value)) return true;
            return blackboard.Variables.TryGetValue(key, out value);
        }

        private static bool TryConvert(object assigned, VariableType targetType, out object value)
        {
            value = null;
            switch (targetType)
            {
                case VariableType.Bool when assigned is bool:
                case VariableType.Int when assigned is int:
                case VariableType.Float when assigned is float:
                case VariableType.String when assigned is string:
                    value = assigned;
                    return true;
                case VariableType.Float when assigned is int intValue:
                    value = (float)intValue;
                    return true;
                default:
                    return false;
            }
        }

        public static bool TryParseLiteral(VariableValueKind kind, string text, out object value)
        {
            value = null;
            switch (kind)
            {
                case VariableValueKind.Bool:
                    if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) value = true;
                    else if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) value = false;
                    return value != null;
                case VariableValueKind.Int:
                    if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int intValue))
                        return false;
                    value = intValue;
                    return true;
                case VariableValueKind.Float:
                    // Mono and .NET disagree on whether an out-of-range number fails or parses as Infinity; both are rejected.
                    if (!float.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture, out float floatValue) || float.IsInfinity(floatValue)) return false;
                    value = floatValue;
                    return true;
                case VariableValueKind.String:
                    value = text ?? string.Empty;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The variable type a literal of this kind produces, or null for a copied variable.</summary>
        public static VariableType? LiteralType(VariableValueKind kind)
        {
            switch (kind)
            {
                case VariableValueKind.Bool: return VariableType.Bool;
                case VariableValueKind.Int: return VariableType.Int;
                case VariableValueKind.Float: return VariableType.Float;
                case VariableValueKind.String: return VariableType.String;
                default: return null;
            }
        }

        /// <summary>Writes the text form used by @set and set:, for example "HasMap=true; Gold-=10".</summary>
        public static string Format(IReadOnlyList<VariableAssignment> assignments)
        {
            if (assignments == null) return string.Empty;
            StringBuilder builder = new StringBuilder();
            for (int index = 0; index < assignments.Count; index++)
            {
                if (assignments[index] == null) continue;
                if (builder.Length > 0) builder.Append("; ");
                builder.Append(Format(assignments[index]));
            }

            return builder.ToString();
        }

        private static string Format(VariableAssignment assignment)
        {
            string symbol = assignment.Operation switch
            {
                VariableAssignmentOperation.AssignIfUnset => "?=",
                VariableAssignmentOperation.Add => "+=",
                VariableAssignmentOperation.Subtract => "-=",
                _ => "=",
            };
            string value = assignment.ValueKind switch
            {
                VariableValueKind.String => QuoteString(assignment.Value),
                VariableValueKind.Bool => (assignment.Value ?? string.Empty).ToLowerInvariant(),
                VariableValueKind.Float => FormatDecimal(assignment.Value),
                // Variable keys and expression text are written as authored.
                _ => assignment.Value ?? string.Empty,
            };
            return assignment.VariableKey + symbol + value;
        }

        /// <summary>
        /// Text reads a number as Float only when it has a '.' with digits on both sides, so a Float
        /// written as 2 or .5 (possible in assets) is written as 2.0 or 0.5 to keep its type.
        /// </summary>
        private static string FormatDecimal(string value)
        {
            string text = value ?? string.Empty;
            if (!TryParseLiteral(VariableValueKind.Float, text, out _)) return text;
            bool negative = text.StartsWith("-", StringComparison.Ordinal);
            string digits = negative ? text.Substring(1) : text;
            int point = digits.IndexOf('.');
            if (point < 0) digits += ".0";
            else
            {
                if (point == 0) digits = "0" + digits;
                if (digits.EndsWith(".", StringComparison.Ordinal)) digits += "0";
            }
            return (negative ? "-" : string.Empty) + digits;
        }

        private static string QuoteString(string value)
        {
            StringBuilder builder = new StringBuilder("'");
            foreach (char character in value ?? string.Empty)
            {
                switch (character)
                {
                    case '\\': builder.Append("\\\\"); break;
                    case '\'': builder.Append("\\'"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default: builder.Append(character); break;
                }
            }

            return builder.Append('\'').ToString();
        }

        /// <summary>Variable keys start with a letter, then use letters, digits or '_' (for example HasMap or Gold_2).</summary>
        public static bool IsValidKey(string key) => ChoiceEntry.IsValidChoiceId(key);
    }
}