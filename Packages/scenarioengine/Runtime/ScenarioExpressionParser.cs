using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ScenarioEngine
{
    internal enum ExpressionTokenKind
    {
        Number,
        String,
        Name,
        Symbol,
    }

    internal struct ExpressionToken
    {
        public ExpressionTokenKind Kind;
        public string Text;
        /// <summary>Unescaped value of a string token.</summary>
        public string Value;
        public int Start;
        public int Length;
    }

    /// <summary>Splits expression text into tokens and builds the node tree, with errors that point at the exact column.</summary>
    internal sealed class ExpressionParser
    {
        private static readonly string[] s_functionNames = { "abs", "min", "max", "clamp", "random" };

        internal static IReadOnlyList<string> FunctionNames => s_functionNames;

        private readonly List<ExpressionToken> _tokens = new List<ExpressionToken>();
        private readonly int _start;
        private int _position;

        public readonly string Text;
        public int End { get; private set; }
        public readonly List<string> VariableKeys = new List<string>();
        public bool UsesRandom { get; private set; }

        public ExpressionParser(string text, int start)
        {
            Text = text;
            _start = start;
        }

        public bool TryTokenize(out ScenarioExpressionError error)
        {
            error = null;
            int index = _start;
            while (index < Text.Length)
            {
                char current = Text[index];
                if (char.IsWhiteSpace(current))
                {
                    index++;
                    continue;
                }

                if (current == ';') break;
                if (!TryReadToken(current, ref index, out error)) return false;
            }

            End = index;
            if (_tokens.Count > 0) return true;
            error = Fail("Expected a value or expression.", index, 0);
            return false;
        }

        /// <summary>Reads the one token that starts at <paramref name="index"/>; failures leave <see cref="End"/> at the problem.</summary>
        private bool TryReadToken(char current, ref int index, out ScenarioExpressionError error)
        {
            if (IsDigit(current)) return TryReadNumberToken(ref index, out error);
            if (IsLetter(current))
            {
                error = null;
                ReadNameToken(ref index);
                return true;
            }

            if (current == '\'' || current == '"') return TryReadStringToken(ref index, out error);
            return TryReadSymbolToken(current, ref index, out error);
        }

        private bool TryReadNumberToken(ref int index, out ScenarioExpressionError error)
        {
            error = null;
            int tokenStart = index;
            while (index < Text.Length && IsDigit(Text[index])) index++;
            if (index + 1 < Text.Length && Text[index] == '.' && IsDigit(Text[index + 1]))
            {
                index++;
                while (index < Text.Length && IsDigit(Text[index])) index++;
            }

            if (index < Text.Length && (IsLetter(Text[index]) || Text[index] == '_' || Text[index] == '.'))
            {
                End = index;
                error = Fail($"'{ReadWord(tokenStart)}' is not a number. Use digits with an optional '.' part, such as 10 or -2.5.", tokenStart, index - tokenStart + 1);
                return false;
            }

            Add(ExpressionTokenKind.Number, tokenStart, index);
            return true;
        }

        private void ReadNameToken(ref int index)
        {
            int tokenStart = index;
            while (index < Text.Length && (IsLetter(Text[index]) || IsDigit(Text[index]) || Text[index] == '_')) index++;
            Add(ExpressionTokenKind.Name, tokenStart, index);
        }

        private bool TryReadStringToken(ref int index, out ScenarioExpressionError error)
        {
            int tokenStart = index;
            if (!TryReadString(ref index, out string value, out error)) return false;
            Add(ExpressionTokenKind.String, tokenStart, index);
            ExpressionToken token = _tokens[_tokens.Count - 1];
            token.Value = value;
            _tokens[_tokens.Count - 1] = token;
            return true;
        }

        private bool TryReadSymbolToken(char current, ref int index, out ScenarioExpressionError error)
        {
            error = null;
            int tokenStart = index;
            string pair = index + 1 < Text.Length ? Text.Substring(index, 2) : null;
            if (pair == "&&" || pair == "||" || pair == "==" || pair == "!=" || pair == "<=" || pair == ">=")
            {
                index += 2;
                Add(ExpressionTokenKind.Symbol, tokenStart, index);
                return true;
            }

            // A single '=' is kept as a token so the parser can tell "Gold = 1" (wants '==') from a missing ';'.
            if ("+-*/%<>!(),=".IndexOf(current) >= 0)
            {
                index++;
                Add(ExpressionTokenKind.Symbol, tokenStart, index);
                return true;
            }

            End = index;
            string message = current switch
            {
                '&' => "Use '&&' for 'and'.",
                '|' => "Use '||' for 'or'.",
                _ => $"'{current}' is not allowed in an expression.",
            };
            error = Fail(message, index, 1);
            return false;
        }

        private bool TryReadString(ref int index, out string value, out ScenarioExpressionError error)
        {
            char quote = Text[index];
            int start = index;
            StringBuilder builder = new StringBuilder();
            index++;
            while (index < Text.Length && Text[index] != quote)
            {
                char current = Text[index];
                if (current == '\\' && index + 1 < Text.Length)
                {
                    char escaped = Text[index + 1];
                    switch (escaped)
                    {
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case '\\': case '\'': case '"': case ';': builder.Append(escaped); break;
                        default: builder.Append(current).Append(escaped); break;
                    }

                    index += 2;
                    continue;
                }

                builder.Append(current);
                index++;
            }

            value = builder.ToString();
            if (index < Text.Length)
            {
                index++;
                error = null;
                return true;
            }

            End = index;
            error = Fail($"Text starting here has no closing {quote}.", start, 1);
            return false;
        }

        private string ReadWord(int start)
        {
            int end = start;
            while (end < Text.Length && (IsLetter(Text[end]) || IsDigit(Text[end]) || Text[end] == '_' || Text[end] == '.')) end++;
            return Text.Substring(start, end - start);
        }

        private void Add(ExpressionTokenKind kind, int start, int end)
        {
            _tokens.Add(new ExpressionToken { Kind = kind, Text = Text.Substring(start, end - start), Start = start, Length = end - start });
        }

        public bool TryParse(out ExpressionNode root, out ScenarioExpressionError error)
        {
            if (!TryParseBinary(0, out root, out error)) return false;
            if (_position >= _tokens.Count) return true;
            ExpressionToken extra = _tokens[_position];
            bool startsAssignment = extra.Kind == ExpressionTokenKind.Name && _position + 1 < _tokens.Count &&
                                    IsAssignmentStart(_tokens[_position + 1].Text);
            string message;
            if (extra.Text == "=") message = "Use '==' to compare values. A single '=' is only for assignments.";
            else if (startsAssignment) message = "Expected ';' between assignments.";
            else message = $"Unexpected '{extra.Text}'. Quote text, or join values with an operator such as + or &&.";
            error = Fail(message, extra.Start, extra.Length);
            root = null;
            return false;
        }

        /// <summary>"Karma=", "Karma+=" or "Karma-=" after a finished value: the writer left out a ';'.</summary>
        private static bool IsAssignmentStart(string symbol) => symbol == "=" || symbol == "+" || symbol == "-";

        private static readonly string[][] s_precedence =
        {
            new[] { "||" },
            new[] { "&&" },
            new[] { "==", "!=" },
            new[] { "<", "<=", ">", ">=" },
            new[] { "+", "-" },
            new[] { "*", "/", "%" },
        };

        private bool TryParseBinary(int level, out ExpressionNode node, out ScenarioExpressionError error)
        {
            if (level == s_precedence.Length) return TryParseUnary(out node, out error);
            if (!TryParseBinary(level + 1, out node, out error)) return false;
            while (_position < _tokens.Count && _tokens[_position].Kind == ExpressionTokenKind.Symbol &&
                   Array.IndexOf(s_precedence[level], _tokens[_position].Text) >= 0)
            {
                ExpressionToken symbol = _tokens[_position++];
                if (!TryParseBinary(level + 1, out ExpressionNode right, out error)) return false;
                node = new ExpressionBinaryNode
                {
                    Operator = symbol.Text,
                    Left = node,
                    Right = right,
                    Start = node.Start,
                    Length = right.Start + right.Length - node.Start,
                };
            }

            return true;
        }

        private bool TryParseUnary(out ExpressionNode node, out ScenarioExpressionError error)
        {
            node = null;
            if (_position < _tokens.Count && _tokens[_position].Kind == ExpressionTokenKind.Symbol &&
                (_tokens[_position].Text == "!" || _tokens[_position].Text == "-"))
            {
                ExpressionToken symbol = _tokens[_position++];
                // "-5" is one literal, so the smallest Int (-2147483648) can be written.
                if (symbol.Text == "-" && _position < _tokens.Count && _tokens[_position].Kind == ExpressionTokenKind.Number &&
                    _tokens[_position].Start == symbol.Start + 1)
                {
                    ExpressionToken number = _tokens[_position++];
                    return TryCreateNumber("-" + number.Text, symbol.Start, number.Start + number.Length - symbol.Start,
                        out node, out error);
                }

                if (!TryParseUnary(out ExpressionNode operand, out error)) return false;
                node = new ExpressionUnaryNode
                {
                    Operator = symbol.Text[0],
                    Operand = operand,
                    Start = symbol.Start,
                    Length = operand.Start + operand.Length - symbol.Start,
                };
                return true;
            }

            return TryParsePrimary(out node, out error);
        }

        private bool TryParsePrimary(out ExpressionNode node, out ScenarioExpressionError error)
        {
            node = null;
            if (_position >= _tokens.Count)
            {
                error = Fail("Expected a value after this point.", End, 0);
                return false;
            }

            ExpressionToken token = _tokens[_position++];
            switch (token.Kind)
            {
                case ExpressionTokenKind.Number:
                    return TryCreateNumber(token.Text, token.Start, token.Length, out node, out error);
                case ExpressionTokenKind.String:
                    error = null;
                    node = new ExpressionLiteralNode { Value = ExpressionValue.FromString(token.Value), Start = token.Start, Length = token.Length };
                    return true;
                case ExpressionTokenKind.Name:
                    return TryParseNameToken(token, out node, out error);
                default:
                    if (token.Text == "(") return TryParseGroup(token, out node, out error);
                    error = Fail($"Expected a value, not '{token.Text}'.", token.Start, token.Length);
                    return false;
            }
        }

        /// <summary>A name is a function call, a true/false literal, or a variable read.</summary>
        private bool TryParseNameToken(ExpressionToken token, out ExpressionNode node, out ScenarioExpressionError error)
        {
            if (_position < _tokens.Count && _tokens[_position].Text == "(")
                return TryParseCall(token, out node, out error);

            error = null;
            if (token.Text.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                token.Text.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                node = new ExpressionLiteralNode
                {
                    Value = ExpressionValue.FromBool(token.Text.Equals("true", StringComparison.OrdinalIgnoreCase)),
                    Start = token.Start,
                    Length = token.Length,
                };
                return true;
            }

            if (!VariableKeys.Contains(token.Text)) VariableKeys.Add(token.Text);
            node = new ExpressionVariableNode { Key = token.Text, Start = token.Start, Length = token.Length };
            return true;
        }

        /// <summary>An expression in parentheses, after its '(' token has been taken.</summary>
        private bool TryParseGroup(ExpressionToken opening, out ExpressionNode node, out ScenarioExpressionError error)
        {
            if (!TryParseBinary(0, out node, out error)) return false;
            if (_position < _tokens.Count && _tokens[_position].Text == ")")
            {
                _position++;
                return true;
            }

            error = Fail("This '(' has no matching ')'.", opening.Start, 1);
            return false;
        }

        private bool TryParseCall(ExpressionToken name, out ExpressionNode node, out ScenarioExpressionError error)
        {
            node = null;
            string functionName = name.Text.ToLowerInvariant();
            if (Array.IndexOf(s_functionNames, functionName) < 0)
            {
                error = Fail($"Unknown function '{name.Text}'. Available: {string.Join(", ", s_functionNames)}.", name.Start, name.Length);
                return false;
            }

            _position++;
            if (!TryParseCallArguments(name, functionName, out List<ExpressionNode> arguments, out error)) return false;

            string usage = functionName switch
            {
                "abs" => "abs(x)",
                "clamp" => "clamp(x, low, high)",
                "random" => "random(min, max)",
                _ => functionName + "(a, b)",
            };
            int expected = ExpectedArgumentCount(functionName);
            if (arguments.Count != expected)
            {
                error = Fail($"{functionName}() takes {expected} value{(expected == 1 ? string.Empty : "s")}: {usage}.", name.Start, name.Length);
                return false;
            }

            if (functionName == "random") UsesRandom = true;
            ExpressionToken closing = _tokens[_position - 1];
            error = null;
            node = new ExpressionCallNode
            {
                Name = functionName,
                Arguments = arguments,
                Start = name.Start,
                Length = closing.Start + closing.Length - name.Start,
            };
            return true;
        }

        /// <summary>Parses the comma-separated arguments after a function's '(' up to and including the ')'.</summary>
        private bool TryParseCallArguments(ExpressionToken name, string functionName, out List<ExpressionNode> arguments,
            out ScenarioExpressionError error)
        {
            error = null;
            arguments = new List<ExpressionNode>();
            if (_position < _tokens.Count && _tokens[_position].Text == ")")
            {
                _position++;
                return true;
            }

            while (true)
            {
                if (!TryParseBinary(0, out ExpressionNode argument, out error)) return false;
                arguments.Add(argument);
                if (_position < _tokens.Count && _tokens[_position].Text == ",")
                {
                    _position++;
                    continue;
                }

                if (_position < _tokens.Count && _tokens[_position].Text == ")")
                {
                    _position++;
                    return true;
                }

                error = Fail($"{functionName}( has no matching ')'. Separate values with ','.", name.Start, name.Length);
                return false;
            }
        }

        private static int ExpectedArgumentCount(string functionName)
        {
            switch (functionName)
            {
                case "abs": return 1;
                case "clamp": return 3;
                default: return 2;
            }
        }

        private bool TryCreateNumber(string text, int start, int length, out ExpressionNode node, out ScenarioExpressionError error)
        {
            node = null;
            error = null;
            bool isFloat = text.IndexOf('.') >= 0;
            if (isFloat)
            {
                if (!VariableAssignment.TryParseLiteral(VariableValueKind.Float, text, out object parsed))
                {
                    error = Fail($"'{text}' is too large for a number.", start, length);
                    return false;
                }

                float floatValue = (float)parsed;
                node = new ExpressionLiteralNode { Value = ExpressionValue.FromFloat(floatValue), SourceText = text, Start = start, Length = length };
                return true;
            }

            if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int intValue))
            {
                error = Fail($"'{text}' is too large for a whole number.", start, length);
                return false;
            }

            node = new ExpressionLiteralNode { Value = ExpressionValue.FromInt(intValue), SourceText = text, Start = start, Length = length };
            return true;
        }

        private static ScenarioExpressionError Fail(string message, int start, int length)
            => new ScenarioExpressionError { Message = message, Start = start, Length = length };

        private static bool IsDigit(char character) => character >= '0' && character <= '9';

        private static bool IsLetter(char character) => (character >= 'a' && character <= 'z') || (character >= 'A' && character <= 'Z');
    }
}