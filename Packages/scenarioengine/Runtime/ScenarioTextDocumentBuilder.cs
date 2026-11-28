using System;
using System.Collections.Generic;

namespace ScenarioEngine
{
    /// <summary>Cuts parsed source text into the editor document's nodes: dialogue lines, commands, comments and broken lines.</summary>
    internal static class ScenarioTextDocumentBuilder
    {
        internal static List<ScenarioTextDocumentNode> BuildDocumentNodes(string text, List<CommandBase> commands,
            List<ScenarioDiagnostic> diagnostics)
        {
            List<ScenarioTextDocumentNode> nodes = new List<ScenarioTextDocumentNode>();
            Dictionary<int, int> commandByLine = MapCommandsBySourceLine(commands);

            int offset = 0;
            int line = 1;
            while (offset < text.Length || (text.Length == 0 && line == 1))
            {
                int lineEnd = FindLineBreakOffset(text, offset);
                int nextLine = SkipLineBreak(text, lineEnd);
                string rawLine = text.Substring(offset, lineEnd - offset);

                if (commandByLine.TryGetValue(line, out int commandIndex))
                {
                    int endLine = GetCommandEndLine(text, line, rawLine, commands[commandIndex], diagnostics);
                    int commandEnd = FindLineEndOffset(text, offset, endLine - line);
                    nodes.Add(new ScenarioTextDocumentNode
                    {
                        Kind = ScenarioTextDocumentNodeKind.Command,
                        Span = new ScenarioTextSpan(offset, commandEnd, line, endLine),
                        RawText = text.Substring(offset, commandEnd - offset),
                        Command = commands[commandIndex],
                        CommandIndex = commandIndex,
                    });
                    offset = FindLineStartOffset(text, endLine + 1);
                    line = endLine + 1;
                    continue;
                }

                ScenarioTextDocumentNodeKind kind = ClassifyLine(rawLine, line, diagnostics);
                nodes.Add(new ScenarioTextDocumentNode
                {
                    Kind = kind,
                    Span = new ScenarioTextSpan(offset, lineEnd, line, line),
                    RawText = rawLine,
                });
                if (nextLine == offset) break;
                offset = nextLine;
                line++;
            }

            return nodes;
        }

        private static Dictionary<int, int> MapCommandsBySourceLine(List<CommandBase> commands)
        {
            Dictionary<int, int> commandByLine = new Dictionary<int, int>();
            for (int commandIndex = 0; commandIndex < commands.Count; commandIndex++)
            {
                if (commands[commandIndex]?.SourceLine > 0)
                    commandByLine[commands[commandIndex].SourceLine] = commandIndex;
            }

            return commandByLine;
        }

        private static int GetCommandEndLine(string text, int startLine, string rawLine, CommandBase command,
            List<ScenarioDiagnostic> diagnostics)
        {
            if (command is not CommandChoice) return startLine;
            int line = startLine;
            int offset = FindLineStartOffset(text, startLine);
            while (offset < text.Length)
            {
                int lineEnd = FindLineBreakOffset(text, offset);
                string current = text.Substring(offset, lineEnd - offset).Trim();
                if (line > startLine && !current.StartsWith("@choice", StringComparison.OrdinalIgnoreCase)) break;
                if (line > startLine && HasDiagnosticAtLine(diagnostics, line)) break;
                int next = SkipLineBreak(text, lineEnd);
                if (next == offset) break;
                offset = next;
                line++;
            }

            return Math.Max(startLine, line - 1);
        }

        /// <summary>Offset of the line break ending the line that contains <paramref name="offset"/>, or the text length.</summary>
        internal static int FindLineBreakOffset(string text, int offset)
        {
            while (offset < text.Length && text[offset] != '\r' && text[offset] != '\n') offset++;
            return offset;
        }

        /// <summary>Offset just past one line break (CR, LF or CRLF) at <paramref name="offset"/>.</summary>
        private static int SkipLineBreak(string text, int offset)
        {
            if (offset < text.Length && text[offset] == '\r') offset++;
            if (offset < text.Length && text[offset] == '\n') offset++;
            return offset;
        }

        private static bool HasDiagnosticAtLine(List<ScenarioDiagnostic> diagnostics, int line)
        {
            for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Count; diagnosticIndex++)
            {
                if (diagnostics[diagnosticIndex].Line == line) return true;
            }

            return false;
        }

        internal static int FindLineStartOffset(string text, int line)
        {
            int offset = 0;
            for (int currentLine = 1; currentLine < line && offset < text.Length; currentLine++)
                offset = SkipLineBreak(text, FindLineBreakOffset(text, offset));
            return offset;
        }

        private static int FindLineEndOffset(string text, int lineStart, int additionalLines)
        {
            int offset = lineStart;
            for (int line = 0; line < additionalLines; line++) offset = SkipLineBreak(text, FindLineBreakOffset(text, offset));
            return FindLineBreakOffset(text, offset);
        }

        private static ScenarioTextDocumentNodeKind ClassifyLine(string rawLine, int line,
            List<ScenarioDiagnostic> diagnostics)
        {
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.StartsWith("#", StringComparison.Ordinal)) return ScenarioTextDocumentNodeKind.Trivia;
            return HasDiagnosticAtLine(diagnostics, line) ? ScenarioTextDocumentNodeKind.Error : ScenarioTextDocumentNodeKind.Unknown;
        }
    }
}