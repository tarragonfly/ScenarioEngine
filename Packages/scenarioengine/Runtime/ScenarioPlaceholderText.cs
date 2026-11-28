using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ScenarioEngine
{
    public sealed class ScenarioPlaceholderText
    {
        private static readonly List<ScenarioExpression> NoExpressions = new List<ScenarioExpression>();

        private readonly List<string> _plainParts;
        private readonly List<ScenarioExpression> _expressions;
        private readonly string _textWithoutBraces;

        public IReadOnlyList<ScenarioExpression> Expressions => _expressions;

        private ScenarioPlaceholderText(List<string> plainParts, List<ScenarioExpression> expressions)
        {
            _plainParts = plainParts;
            _expressions = expressions;
        }

        private ScenarioPlaceholderText(string textWithoutBraces)
        {
            _textWithoutBraces = textWithoutBraces;
            _expressions = NoExpressions;
        }

        public static bool ContainsBraces(string text)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOfAny(Braces) >= 0;
        }

        public static int FindBraceSpanEnd(string text, int index)
        {
            if (text[index] != '{') return -1;
            if (index + 1 < text.Length && text[index + 1] == '{') return index + 1;
            return FindClosingBrace(text, index + 1);
        }

        public static string ChangeTextOutsideBraceSpans(string text, Func<string, string> change)
        {
            string source = text ?? string.Empty;
            if (!ContainsBraces(source)) return change(source);

            StringBuilder changed = new StringBuilder(source.Length);
            int plainStart = 0;
            for (int index = 0; index < source.Length; index++)
            {
                int braceSpanEnd = FindBraceSpanEnd(source, index);
                if (braceSpanEnd <= index) continue;

                changed.Append(change(source.Substring(plainStart, index - plainStart)));
                changed.Append(source, index, braceSpanEnd - index + 1);
                index = braceSpanEnd;
                plainStart = braceSpanEnd + 1;
            }

            changed.Append(change(source.Substring(plainStart)));
            return changed.ToString();
        }

        public static bool TryParse(string text, out ScenarioPlaceholderText parsed, out ScenarioExpressionError error)
        {
            parsed = null;
            error = null;
            string source = text ?? string.Empty;
            if (!ContainsBraces(source))
            {
                parsed = new ScenarioPlaceholderText(source);
                return true;
            }

            List<string> plainParts = new List<string>();
            List<ScenarioExpression> expressions = new List<ScenarioExpression>();
            StringBuilder plain = new StringBuilder();
            int index = 0;
            while (index < source.Length)
            {
                char character = source[index];
                bool isBrace = character == '{' || character == '}';
                if (!isBrace)
                {
                    plain.Append(character);
                    index++;
                    continue;
                }

                if (index + 1 < source.Length && source[index + 1] == character)
                {
                    plain.Append(character);
                    index += 2;
                    continue;
                }

                if (!TryParsePlaceholder(source, index, out ScenarioExpression expression, out int closingBrace, out error))
                    return false;
                plainParts.Add(plain.ToString());
                plain.Clear();
                expressions.Add(expression);
                index = closingBrace + 1;
            }

            plainParts.Add(plain.ToString());
            parsed = new ScenarioPlaceholderText(plainParts, expressions);
            return true;
        }

        public static bool TryFill(string text, ScenarioExpressionInputs inputs, out string shownText, out string error)
        {
            shownText = text;
            error = null;
            if (!ContainsBraces(text)) return true;
            if (TryParse(text, out ScenarioPlaceholderText parsed, out ScenarioExpressionError parseError))
                return parsed.TryFill(inputs, out shownText, out error);

            shownText = null;
            error = parseError.Message;
            return false;
        }

        public bool TryFill(ScenarioExpressionInputs inputs, out string shownText, out string error)
        {
            shownText = _textWithoutBraces;
            error = null;
            if (_plainParts == null) return true;

            shownText = null;
            StringBuilder shown = new StringBuilder(_plainParts[0]);
            for (int index = 0; index < _expressions.Count; index++)
            {
                ScenarioExpression expression = _expressions[index];
                if (!expression.TryEvaluate(inputs, out object value, out string evaluationError))
                {
                    error = $"'{{{expression.Source}}}' could not be worked out: {evaluationError}";
                    return false;
                }

                shown.Append(FormatValue(value)).Append(_plainParts[index + 1]);
            }

            shownText = shown.ToString();
            return true;
        }

        private const string FloatFormat = "0.######";

        private static readonly char[] Braces = { '{', '}' };

        private static bool TryParsePlaceholder(string source, int braceIndex, out ScenarioExpression expression,
            out int closingBrace, out ScenarioExpressionError error)
        {
            expression = null;
            closingBrace = -1;
            if (source[braceIndex] == '}')
            {
                error = ErrorAt(braceIndex, 1, "'}' has no opening '{'. Write }} for a literal brace.");
                return false;
            }

            closingBrace = FindClosingBrace(source, braceIndex + 1);
            if (closingBrace < 0)
            {
                error = ErrorAt(braceIndex, 1, "'{' has no closing '}'. Write {{ for a literal brace.");
                return false;
            }

            int expressionStart = braceIndex + 1;
            string expressionText = source.Substring(expressionStart, closingBrace - expressionStart);
            if (string.IsNullOrWhiteSpace(expressionText))
            {
                error = ErrorAt(braceIndex, closingBrace - braceIndex + 1,
                    "The placeholder is empty. Write a variable name such as {Gold}, or {{ for a literal brace.");
                return false;
            }

            if (!ScenarioExpression.TryParsePrefix(expressionText, 0, out expression, out int expressionEnd, out error))
            {
                error.Start += expressionStart;
                return false;
            }

            if (expressionEnd < expressionText.Length)
            {
                error = ErrorAt(expressionStart + expressionEnd, 1, "';' cannot appear in a text placeholder.");
                return false;
            }

            if (expression.UsesRandom)
            {
                error = ErrorAt(braceIndex, closingBrace - braceIndex + 1,
                    "random() cannot be used in text. Roll into a variable with @set first, then show that variable.");
                return false;
            }

            return true;
        }

        private static int FindClosingBrace(string source, int start)
        {
            char openQuote = '\0';
            for (int index = start; index < source.Length; index++)
            {
                char character = source[index];
                if (openQuote != '\0')
                {
                    if (character == '\\') index++;
                    else if (character == openQuote) openQuote = '\0';
                }
                else if (character == '\'' || character == '"') openQuote = character;
                else if (character == '}') return index;
            }

            return -1;
        }

        private static ScenarioExpressionError ErrorAt(int start, int length, string message)
        {
            return new ScenarioExpressionError { Message = message, Start = start, Length = length };
        }

        private static string FormatFloat(float value)
        {
            if (value == 0f) return "0";

            string rounded = value.ToString(FloatFormat, CultureInfo.InvariantCulture);
            bool roundedToZero = rounded == "0" || rounded == "-0";
            return roundedToZero ? WithoutExponent(value.ToString("R", CultureInfo.InvariantCulture)) : rounded;
        }

        private static string WithoutExponent(string smallNumber)
        {
            int exponentIndex = smallNumber.IndexOf('E');
            if (exponentIndex < 0) return smallNumber;

            string mantissa = smallNumber.Substring(0, exponentIndex);
            int exponent = int.Parse(smallNumber.Substring(exponentIndex + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            string digits = mantissa.TrimStart('-').Replace(".", string.Empty);
            return (mantissa[0] == '-' ? "-0." : "0.") + new string('0', -exponent - 1) + digits;
        }

        private static string FormatValue(object value)
        {
            return value switch
            {
                bool boolValue => boolValue ? "true" : "false",
                int intValue => intValue.ToString(CultureInfo.InvariantCulture),
                float floatValue => FormatFloat(floatValue),
                string stringValue => stringValue,
                _ => string.Empty,
            };
        }
    }
}