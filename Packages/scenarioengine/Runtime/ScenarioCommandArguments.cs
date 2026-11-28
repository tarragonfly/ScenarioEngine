using System;
using System.Collections.Generic;
using System.Text;

using static ScenarioEngine.ScenarioAssignmentParser;
using static ScenarioEngine.ScenarioConditionTextParser;
using static ScenarioEngine.ScenarioParseDiagnostics;
using static ScenarioEngine.ScenarioTextParser;

namespace ScenarioEngine
{
    /// <summary>Splits a command line into its keyword and named or positional arguments, decodes quotes and escapes, and checks them against the command's descriptor.</summary>
    internal static class ScenarioCommandArguments
    {
        /// <summary>Extracts the keyword from "@keyword ..." (without the @).</summary>
        internal static string ExtractKeyword(string trimmed)
        {
            int start = 1; // skip '@'
            int end = start;
            while (end < trimmed.Length && !char.IsWhiteSpace(trimmed[end]))
                end++;
            return trimmed.Substring(start, end - start);
        }

        internal static void ParseArguments(string argsRaw, string keyword, int lineNum, List<string> errors,
            out Dictionary<string, string> named, out List<string> positional)
        {
            named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            positional = new List<string>();
            if (string.IsNullOrEmpty(argsRaw)) return;

            ScenarioTextCommandDescriptor descriptor = FindDescriptor(keyword);
            foreach (string token in Tokenize(argsRaw))
            {
                int colon = FindNamedArgumentColon(token, descriptor);
                if (colon > 0)
                {
                    string key = token.Substring(0, colon).ToLowerInvariant();
                    string val = DecodeTokenValue(token.Substring(colon + 1));
                    if (named.ContainsKey(key))
                    {
                        errors.Add(Error(lineNum, $"@{keyword}: duplicate named argument '{key}'."));
                        continue;
                    }

                    named.Add(key, val);
                    continue;
                }

                int equals = FindRemovedEqualsArgument(token, descriptor);
                if (equals > 0)
                {
                    string name = token.Substring(0, equals);
                    errors.Add(Error(lineNum, $"@{keyword}: named arguments use ':' now. Write '{name}:{token.Substring(equals + 1)}' instead of '{token}'."));
                    continue;
                }

                positional.Add(DecodeTokenValue(token));
            }
        }

        internal static int FindNamedArgumentColon(string token, ScenarioTextCommandDescriptor descriptor)
        {
            int colon = FindUnquoted(token, ':');
            if (colon <= 0) return -1;
            string name = token.Substring(0, colon);
            if (!VariableAssignment.IsValidKey(name)) return -1;
            if (descriptor == null || descriptor.AllowExtraNamedArguments || descriptor.FindArgument(name) != null)
                return colon;
            if (descriptor.AllowExtraPositionalArguments) return -1;

            int operatorEnd = colon + 1;
            while (operatorEnd < token.Length && IsAsciiLetter(token[operatorEnd])) operatorEnd++;
            bool readsAsCondition = TryParseConditionOperator(token.Substring(colon + 1, operatorEnd - colon - 1), out _) &&
                                    (operatorEnd == token.Length || token[operatorEnd] == ':');
            return readsAsCondition ? -1 : colon;
        }

        /// <summary>Index of the '=' in an old-style named argument such as true=Rich, or -1.</summary>
        private static int FindRemovedEqualsArgument(string token, ScenarioTextCommandDescriptor descriptor)
        {
            int equals = FindUnquoted(token, '=');
            if (equals <= 0) return -1;
            string name = token.Substring(0, equals);
            if (!VariableAssignment.IsValidKey(name)) return -1;
            bool isArgumentName = descriptor == null || descriptor.AllowExtraNamedArguments || descriptor.FindArgument(name) != null;
            return isArgumentName ? equals : -1;
        }

        /// <summary>First <paramref name="target"/> outside double quotes, skipping backslash escapes; -1 when absent.</summary>
        internal static int FindUnquoted(string text, char target, int start = 0, int end = -1)
        {
            if (end < 0) end = text.Length;
            bool inQuotes = false;
            for (int index = start; index < end; index++)
            {
                char current = text[index];
                if (current == '\\' && index + 1 < end)
                {
                    index++;
                    continue;
                }

                if (current == '"') inQuotes = !inQuotes;
                else if (current == target && !inQuotes) return index;
            }

            return -1;
        }

        internal static bool ValidateArguments(ScenarioTextCommandDescriptor descriptor,
            Dictionary<string, string> named, List<string> positional, int lineNum, List<string> errors)
        {
            bool valid = true;
            HashSet<ScenarioTextArgumentDescriptor> usedArguments = new HashSet<ScenarioTextArgumentDescriptor>();
            foreach (KeyValuePair<string, string> pair in named)
            {
                ScenarioTextArgumentDescriptor argument = descriptor.FindArgument(pair.Key);
                if (argument == null)
                {
                    if (descriptor.AllowExtraNamedArguments) continue;
                    errors.Add(Error(lineNum, $"@{descriptor.Keyword}: unknown named argument '{pair.Key}'."));
                    valid = false;
                    continue;
                }
                if (usedArguments.Add(argument)) continue;
                errors.Add(Error(lineNum,
                    $"@{descriptor.Keyword}: argument '{argument.Name}' was supplied more than once through aliases."));
                valid = false;
            }

            if (descriptor.AllowExtraPositionalArguments) return valid;

            int availablePositions = 0;
            for (int index = 0; index < descriptor.Arguments.Count; index++)
            {
                ScenarioTextArgumentDescriptor argument = descriptor.Arguments[index];
                if (argument.Position >= 0 && !HasNamedArgument(named, argument)) availablePositions++;
            }

            if (positional.Count <= availablePositions) return valid;
            errors.Add(Error(lineNum,
                $"@{descriptor.Keyword}: too many positional arguments; expected at most {availablePositions}."));
            return false;
        }

        private static bool HasNamedArgument(Dictionary<string, string> named, ScenarioTextArgumentDescriptor argument)
        {
            foreach (string name in named.Keys)
            {
                if (argument.Accepts(name)) return true;
            }
            return false;
        }

        /// <summary>Start and end of every token on the line, split on whitespace outside double quotes; the quotes stay in the token.</summary>
        internal static IEnumerable<(int Start, int End)> ArgumentSpans(string line)
        {
            bool inQuotes = false;
            int tokenStart = 0;
            for (int index = 0; index <= line.Length; index++)
            {
                bool atEnd = index == line.Length;
                if (!atEnd && line[index] == '"' && !IsEscaped(line, index)) inQuotes = !inQuotes;
                if (!atEnd && (inQuotes || !char.IsWhiteSpace(line[index]))) continue;
                if (index > tokenStart) yield return (tokenStart, index);
                tokenStart = index + 1;
            }
        }

        internal static List<string> Tokenize(string line)
        {
            List<string> tokens = new List<string>();
            foreach ((int start, int end) in ArgumentSpans(line)) tokens.Add(line.Substring(start, end - start));
            return tokens;
        }

        internal static bool IsEscaped(string value, int index)
        {
            int backslashCount = 0;
            for (int backslashIndex = index - 1;
                 backslashIndex >= 0 && value[backslashIndex] == '\\';
                 backslashIndex--)
            {
                backslashCount++;
            }
            return backslashCount % 2 != 0;
        }

        private static string DecodeTokenValue(string value)
        {
            string decoded = value?.Trim() ?? string.Empty;
            if (decoded.Length >= 2 && decoded[0] == '"' && decoded[decoded.Length - 1] == '"')
                decoded = decoded.Substring(1, decoded.Length - 2);

            return DecodeEscapes(decoded);
        }

        internal static string DecodeEscapes(string decoded)
        {
            StringBuilder result = new StringBuilder(decoded.Length);
            for (int index = 0; index < decoded.Length; index++)
            {
                char current = decoded[index];
                if (current == '\\' && index + 1 < decoded.Length)
                {
                    char escaped = decoded[index + 1];
                    switch (escaped)
                    {
                        case '\\': result.Append('\\'); index++; break;
                        case '"': result.Append('"'); index++; break;
                        case 'n': result.Append('\n'); index++; break;
                        case 'r': result.Append('\r'); index++; break;
                        case 't': result.Append('\t'); index++; break;
                        default: result.Append(current); break;
                    }
                }
                else
                {
                    result.Append(current);
                }
            }

            return result.ToString();
        }

        internal static bool TryReadTextId(ref string text, ref string id, int lineNum, List<string> errors)
        {
            if (!ScenarioTextIdMarker.TryRead(text, out string prose, out string markerId, out string error))
                return Fail(errors, lineNum, error);
            if (markerId != null && !string.IsNullOrEmpty(id) && !string.Equals(id, markerId, StringComparison.Ordinal))
                return Fail(errors, lineNum, "The trailing text ID and the id argument disagree. Keep one permanent ID.");
            text = prose;
            id = markerId ?? id;
            return true;
        }

        internal static string GetMixedString(Dictionary<string, string> named, List<string> positional,
            string key, params string[] orderedKeys)
        {
            if (named.TryGetValue(key, out string v)) return v;
            int fieldOrder = Array.IndexOf(orderedKeys, key);
            if (fieldOrder < 0) return null;

            int positionalIndex = fieldOrder;
            for (int i = 0; i < fieldOrder; i++)
            {
                if (named.ContainsKey(orderedKeys[i])) positionalIndex--;
            }
            if (positionalIndex >= 0 && positionalIndex < positional.Count) return positional[positionalIndex];
            return null;
        }

        internal static bool HasBalancedQuotes(string value)
        {
            int quoteCount = 0;
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != '"') continue;
                int backslashCount = 0;
                for (int backslashIndex = i - 1;
                     backslashIndex >= 0 && value[backslashIndex] == '\\';
                     backslashIndex--)
                {
                    backslashCount++;
                }

                if (backslashCount % 2 == 0) quoteCount++;
            }

            return quoteCount % 2 == 0;
        }
    }
}