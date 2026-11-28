using System.Collections.Generic;

namespace ScenarioEngine
{
    /// <summary>Reads an assignment list such as <c>Gold-=10; HasMap=true</c> into VariableAssignments, with column-accurate errors.</summary>
    internal static class ScenarioAssignmentParser
    {
        /// <param name="errorIndex">0-based offset of the problem in <paramref name="text"/>.</param>
        /// <param name="errorLength">Length of the offending token, at least 1 when known.</param>
        internal static bool TryParseAssignments(string text, out List<VariableAssignment> assignments, out string error,
            out int errorIndex, out int errorLength)
        {
            assignments = new List<VariableAssignment>();
            error = null;
            errorIndex = 0;
            errorLength = 1;
            string source = text ?? string.Empty;
            int index = 0;
            while (true)
            {
                SkipWhitespace(source, ref index);
                if (index >= source.Length) return true;
                if (source[index] == ';')
                {
                    index++;
                    continue;
                }

                if (!TryReadAssignment(source, ref index, out VariableAssignment assignment,
                        out AssignmentParseError parseError))
                {
                    error = parseError.Message;
                    errorIndex = parseError.Index;
                    errorLength = parseError.Length;
                    return false;
                }

                assignments.Add(assignment);
                SkipWhitespace(source, ref index);
                if (index >= source.Length) return true;
                if (source[index] != ';')
                {
                    error = $"Column {index + 1}: Expected ';' between assignments.";
                    errorIndex = index;
                    return false;
                }
                index++;
            }
        }

        /// <summary>Where an assignment list stopped parsing: the message plus the offending token's offset and length.</summary>
        private struct AssignmentParseError
        {
            public string Message;
            public int Index;
            public int Length;
        }

        /// <summary>Records where the list stopped parsing, with the 1-based column in front of the message, and hands back false.</summary>
        private static bool Fail(out AssignmentParseError parseError, int index, int length, string message)
        {
            parseError = new AssignmentParseError { Message = $"Column {index + 1}: {message}", Index = index, Length = length };
            return false;
        }

        /// <summary>Reads one Key=Value assignment (or Key++/Key--) starting at <paramref name="index"/>.</summary>
        private static bool TryReadAssignment(string source, ref int index, out VariableAssignment assignment,
            out AssignmentParseError parseError)
        {
            assignment = null;
            int keyStart = index;
            string key = ReadIdentifier(source, ref index);
            if (key == null) return Fail(out parseError, keyStart, 1, "Expected a variable name.");
            parseError = default;
            SkipWhitespace(source, ref index);
            assignment = new VariableAssignment { VariableKey = key };
            int operatorStart = index;
            string symbol = ReadAssignmentOperator(source, ref index);
            switch (symbol)
            {
                case "++":
                case "--":
                    assignment.Operation = symbol == "++" ? VariableAssignmentOperation.Add : VariableAssignmentOperation.Subtract;
                    assignment.ValueKind = VariableValueKind.Int;
                    assignment.Value = "1";
                    return true;
                case "=":
                case "?=":
                case "+=":
                case "-=":
                    assignment.Operation = AssignmentOperationFromSymbol(symbol);
                    return TryReadAssignmentValue(source, ref index, assignment, key, symbol, out parseError);
                default:
                    return Fail(out parseError, operatorStart, 1, $"Expected '=', '?=', '+=', '-=', '++' or '--' after '{key}'.");
            }
        }

        /// <summary>Maps '=', '?=', '+=' or '-=' to its assignment operation.</summary>
        private static VariableAssignmentOperation AssignmentOperationFromSymbol(string symbol)
        {
            switch (symbol)
            {
                case "?=": return VariableAssignmentOperation.AssignIfUnset;
                case "+=": return VariableAssignmentOperation.Add;
                case "-=": return VariableAssignmentOperation.Subtract;
                default: return VariableAssignmentOperation.Assign;
            }
        }

        /// <summary>Reads the value expression after the operator and rejects non-numeric values for += and -=.</summary>
        private static bool TryReadAssignmentValue(string source, ref int index, VariableAssignment assignment,
            string key, string symbol, out AssignmentParseError parseError)
        {
            parseError = default;
            SkipWhitespace(source, ref index);
            int valueStart = index;
            if (!ScenarioExpression.TryParsePrefix(source, index, out ScenarioExpression value, out int valueEnd,
                    out ScenarioExpressionError valueError))
                return Fail(out parseError, valueError.Start, valueError.Length, valueError.Message);

            index = valueEnd;
            SetAssignmentValue(assignment, value);
            bool isArithmetic = assignment.Operation == VariableAssignmentOperation.Add ||
                                assignment.Operation == VariableAssignmentOperation.Subtract;
            if (isArithmetic && (assignment.ValueKind == VariableValueKind.Bool || assignment.ValueKind == VariableValueKind.String))
                return Fail(out parseError, valueStart, valueEnd - valueStart, $"'{key}{symbol}' needs a number.");
            return true;
        }

        /// <summary>A literal or a plain key keeps the phase 1 value kinds; anything else is stored as expression text.</summary>
        private static void SetAssignmentValue(VariableAssignment assignment, ScenarioExpression value)
        {
            if (value.IsLiteral(out VariableValueKind kind, out string literal))
            {
                assignment.ValueKind = kind;
                assignment.Value = literal;
            }
            else if (value.IsVariable(out string sourceKey))
            {
                assignment.ValueKind = VariableValueKind.Variable;
                assignment.Value = sourceKey;
            }
            else
            {
                assignment.ValueKind = VariableValueKind.Expression;
                assignment.Value = value.Source;
            }
        }

        internal static void SkipWhitespace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
        }

        internal static string ReadIdentifier(string text, ref int index)
        {
            if (index >= text.Length || !IsAsciiLetter(text[index])) return null;
            int start = index;
            while (index < text.Length && (IsAsciiLetter(text[index]) || IsAsciiDigit(text[index]) || text[index] == '_'))
                index++;
            return text.Substring(start, index - start);
        }

        internal static bool IsAsciiLetter(char character)
            => (character >= 'a' && character <= 'z') || (character >= 'A' && character <= 'Z');

        private static string ReadAssignmentOperator(string text, ref int index)
        {
            if (index >= text.Length) return null;
            if (index + 1 < text.Length)
            {
                string pair = text.Substring(index, 2);
                if (pair == "++" || pair == "--" || pair == "?=" || pair == "+=" || pair == "-=")
                {
                    index += 2;
                    return pair;
                }
            }
            if (text[index] != '=') return null;
            index++;
            return "=";
        }

        private static bool IsAsciiDigit(char character) => character >= '0' && character <= '9';
    }
}