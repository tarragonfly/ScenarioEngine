using System;
using System.Collections.Generic;

using UnityEngine;

using static ScenarioEngine.ScenarioCommandArguments;
using static ScenarioEngine.ScenarioTextDocumentBuilder;

namespace ScenarioEngine
{
    /// <summary>Formats parser errors and warnings, remembers exact columns for errors inside argument values, and turns them into ScenarioDiagnostics.</summary>
    internal static class ScenarioParseDiagnostics
    {
        [ThreadStatic] private static bool s_suppressDiagnosticsLogging;

        // The raw line being parsed and exact column ranges for errors inside argument values (expressions and
        // assignment lists), so the text editor underlines the offending token instead of the whole line.
        [ThreadStatic] private static string s_currentLine;

        [ThreadStatic] private static Dictionary<string, KeyValuePair<int, int>> s_errorColumns;

        internal static bool SuppressLogging { get => s_suppressDiagnosticsLogging; set => s_suppressDiagnosticsLogging = value; }

        internal static string CurrentLine { get => s_currentLine; set => s_currentLine = value; }

        internal static void ClearErrorColumns() => s_errorColumns?.Clear();

        /// <summary>Turns parser messages into diagnostics, with exact columns where the parser recorded them.</summary>
        internal static List<ScenarioDiagnostic> CreateDiagnostics(string text, List<string> errors)
        {
            List<ScenarioDiagnostic> diagnostics = new List<ScenarioDiagnostic>(errors.Count);
            for (int i = 0; i < errors.Count; i++)
            {
                string error = errors[i];
                int line = ParseDiagnosticLine(error);
                ScenarioDiagnosticSeverity severity = error.Contains(" WARNING:")
                    ? ScenarioDiagnosticSeverity.Warning
                    : ScenarioDiagnosticSeverity.Error;
                string message = error;
                int separator = error.IndexOf(": ", StringComparison.Ordinal);
                if (separator >= 0) message = error.Substring(separator + 2);
                int startColumn;
                int endColumn;
                if (s_errorColumns != null && s_errorColumns.TryGetValue(error, out KeyValuePair<int, int> columns))
                {
                    startColumn = columns.Key;
                    endColumn = columns.Value;
                }
                else GetDiagnosticColumns(text, line, message, out startColumn, out endColumn);
                diagnostics.Add(new ScenarioDiagnostic(severity, "SCN-PARSE", message, null, line)
                {
                    StartColumn = startColumn,
                    EndColumn = endColumn,
                });
            }

            return diagnostics;
        }

        private static void GetDiagnosticColumns(string text, int line, string message, out int startColumn,
            out int endColumn)
        {
            startColumn = 0;
            endColumn = 0;
            if (string.IsNullOrEmpty(text) || line <= 0) return;
            int lineStart = FindLineStartOffset(text, line);
            if (lineStart >= text.Length) return;
            int lineEnd = FindLineBreakOffset(text, lineStart);
            string sourceLine = text.Substring(lineStart, lineEnd - lineStart);

            string token = ExtractDiagnosticToken(message);
            if (!string.IsNullOrEmpty(token))
            {
                bool findSecond = message.IndexOf("duplicate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  message.IndexOf("more than once", StringComparison.OrdinalIgnoreCase) >= 0;
                if (FindNamedArgumentSpan(sourceLine, token, findSecond, out int nameStart, out int nameEnd))
                {
                    startColumn = nameStart + 1;
                    endColumn = nameEnd;
                    return;
                }
            }

            if (message.IndexOf("too many positional arguments", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                int expected = ExtractExpectedPositionCount(message);
                if (FindSurplusPositionalSpan(sourceLine, expected, out int surplusStart, out int surplusEnd))
                {
                    startColumn = surplusStart + 1;
                    endColumn = surplusEnd;
                    return;
                }
            }

            int offset = lineStart;
            while (offset < lineEnd && char.IsWhiteSpace(text[offset])) offset++;
            startColumn = offset - lineStart + 1;
            endColumn = Math.Max(startColumn, lineEnd - lineStart);
        }

        private static bool FindNamedArgumentSpan(string line, string name, bool findSecond,
            out int nameStart, out int nameEnd)
        {
            nameStart = -1;
            nameEnd = -1;
            int found = 0;
            foreach ((int start, int end) in ArgumentSpans(line))
            {
                if (!NamedArgumentNameMatches(line, start, end, name, out int colon)) continue;
                found++;
                if (findSecond && found < 2) continue;
                nameStart = start;
                nameEnd = colon;
                return true;
            }
            return false;
        }

        /// <summary>True when the token in [tokenStart, tokenEnd) is "name:value" for the given argument name.</summary>
        private static bool NamedArgumentNameMatches(string line, int tokenStart, int tokenEnd, string name,
            out int colonIndex)
        {
            colonIndex = FindUnquoted(line, ':', tokenStart, tokenEnd);
            if (colonIndex <= tokenStart) return false;
            string argName = line.Substring(tokenStart, colonIndex - tokenStart);
            return string.Equals(argName, name, StringComparison.OrdinalIgnoreCase);
        }

        private static int ExtractExpectedPositionCount(string message)
        {
            int marker = message.IndexOf("expected at most ", StringComparison.OrdinalIgnoreCase);
            if (marker < 0) return 0;
            int start = marker + "expected at most ".Length;
            int end = start;
            while (end < message.Length && char.IsDigit(message[end])) end++;
            return int.TryParse(message.Substring(start, end - start), out int count) ? count : 0;
        }

        private static bool FindSurplusPositionalSpan(string line, int expected, out int spanStart, out int spanEnd)
        {
            spanStart = -1;
            spanEnd = -1;
            int positional = 0;
            bool seenNonEmpty = false;
            string keyword = null;
            foreach ((int start, int end) in ArgumentSpans(line))
            {
                if (!TokenCountsAsPositional(line.Substring(start, end - start), ref keyword, ref seenNonEmpty)) continue;
                if (positional == expected)
                {
                    spanStart = start;
                    spanEnd = end;
                    return true;
                }
                positional++;
            }
            return false;
        }

        /// <summary>
        /// True when the token is a positional value. The first token is the @keyword itself, which is
        /// remembered so later tokens can be matched against that command's named arguments.
        /// </summary>
        private static bool TokenCountsAsPositional(string token, ref string keyword, ref bool seenNonEmpty)
        {
            bool isKeyword = !seenNonEmpty && token.StartsWith("@", StringComparison.Ordinal);
            seenNonEmpty = true;
            if (isKeyword)
            {
                keyword = token.Substring(1);
                return false;
            }
            return ScenarioTextParser.FindNamedArgumentColon(token, keyword) < 0;
        }

        private static string ExtractDiagnosticToken(string message)
        {
            if (string.IsNullOrEmpty(message)) return null;
            int start = message.IndexOf('\'');
            if (start < 0) return null;
            int end = message.IndexOf('\'', start + 1);
            return end > start + 1 ? message.Substring(start + 1, end - start - 1) : null;
        }

        internal static string ErrorInArgument(int line, string argumentName, int valueIndex, int length, string message)
        {
            int valueStart = FindArgumentValueStart(argumentName);
            if (valueStart < 0) return Error(line, message);
            int startColumn = valueStart + valueIndex + 1;
            return ErrorAt(line, startColumn, startColumn + Math.Max(1, length) - 1, message);
        }

        private static readonly char[] s_charactersDecodingCanProduce = { '|', '"', '\\', '\n', '\r', '\t' };

        internal static int FindPositionalValueStart(string text)
        {
            if (s_currentLine == null || text.IndexOfAny(s_charactersDecodingCanProduce) >= 0) return -1;

            string keyword = null;
            bool seenNonEmpty = false;
            foreach ((int start, int end) in ArgumentSpans(s_currentLine))
            {
                if (!TokenCountsAsPositional(s_currentLine.Substring(start, end - start), ref keyword, ref seenNonEmpty)) continue;

                int valueStart = s_currentLine[start] == '"' ? start + 1 : start;
                if (string.CompareOrdinal(s_currentLine, valueStart, text, 0, text.Length) == 0) return valueStart;
            }

            return -1;
        }

        internal static int FindArgumentValueStart(string argumentName)
        {
            if (s_currentLine == null || !FindNamedArgumentSpan(s_currentLine, argumentName, false, out _, out int colon))
                return -1;
            int valueStart = colon + 1;
            if (valueStart < s_currentLine.Length && s_currentLine[valueStart] == '"') valueStart++;
            return valueStart;
        }

        internal static string ErrorAt(int line, int startColumn, int endColumn, string message)
        {
            string error = Error(line, message);
            s_errorColumns ??= new Dictionary<string, KeyValuePair<int, int>>(StringComparer.Ordinal);
            s_errorColumns[error] = new KeyValuePair<int, int>(startColumn, endColumn);
            return error;
        }

        private static int ParseDiagnosticLine(string diagnostic)
        {
            if (string.IsNullOrEmpty(diagnostic)) return 0;

            int numberStart;
            int numberEnd;
            if (diagnostic[0] == 'L')
            {
                numberStart = 1;
                numberEnd = diagnostic.IndexOf(' ');
            }
            else if (diagnostic.StartsWith("[line ", StringComparison.OrdinalIgnoreCase))
            {
                numberStart = 6;
                numberEnd = diagnostic.IndexOf(']', numberStart);
            }
            else
            {
                return 0;
            }

            return numberEnd > numberStart &&
                   int.TryParse(diagnostic.Substring(numberStart, numberEnd - numberStart), out int line)
                ? line
                : 0;
        }

        /// <summary>Adds the error and hands back false, so a check can report and return in one line.</summary>
        internal static bool Fail(List<string> errors, int line, string msg)
        {
            errors.Add(Error(line, msg));
            return false;
        }

        /// <summary>Adds the error and hands back null, so a parser can report and return in one line.</summary>
        internal static T Fail<T>(List<string> errors, int line, string msg) where T : class
        {
            errors.Add(Error(line, msg));
            return null;
        }

        internal static string Warn(int line, string msg)
        {
            if (!s_suppressDiagnosticsLogging) Debug.LogWarning($"[ScenarioParser] Line {line}: {msg}");
            return $"L{line} WARNING: {msg}";
        }

        internal static bool HasErrors(List<string> diagnostics)
        {
            for (int index = 0; index < diagnostics.Count; index++)
            {
                if (diagnostics[index].Contains(" ERROR:")) return true;
            }

            return false;
        }

        internal static string Error(int line, string msg)
        {
            if (!s_suppressDiagnosticsLogging) Debug.LogError($"[ScenarioParser] Line {line}: {msg}");
            return $"L{line} ERROR: {msg}";
        }
    }
}