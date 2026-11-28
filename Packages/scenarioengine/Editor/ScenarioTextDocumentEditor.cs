using System;

namespace ScenarioEngine.Editor
{
    /// <summary>Performs source-preserving edits against parser-owned command spans.</summary>
    public static class ScenarioTextDocumentEditor
    {
        public static bool TryInsertCommand(ScenarioTextDocument document, string commandText, out string text)
        {
            return TryInsertCommand(document, document?.Commands.Count - 1 ?? -1, commandText, out text);
        }

        public static bool TryInsertCommand(ScenarioTextDocument document, int afterCommandIndex, string commandText,
            out string text)
        {
            text = document?.Text;
            if (document == null || string.IsNullOrWhiteSpace(commandText)) return false;
            commandText = NormalizeLineEndings(commandText, document.NewLine);
            if (string.IsNullOrEmpty(document.Text))
            {
                text = commandText;
                return true;
            }

            if (afterCommandIndex >= 0 &&
                document.TryGetCommandNode(afterCommandIndex, out ScenarioTextDocumentNode previous))
            {
                text = document.Text.Insert(previous.Span.End, document.NewLine + commandText);
                return true;
            }

            bool hasFinalLineBreak = EndsWithLineBreak(document.Text);
            string separator = hasFinalLineBreak ? string.Empty : document.NewLine;
            string finalLineBreak = hasFinalLineBreak ? document.NewLine : string.Empty;
            text = document.Text + separator + commandText + finalLineBreak;
            return true;
        }

        /// <summary>
        /// Inserts a command so it becomes command number <paramref name="commandIndex"/>. Later positions
        /// go after the previous command, so a comment above the displaced command stays with it.
        /// </summary>
        public static bool TryInsertCommandAt(ScenarioTextDocument document, int commandIndex, string commandText,
            out string text)
        {
            if (commandIndex > 0 || document == null ||
                !document.TryGetCommandNode(0, out ScenarioTextDocumentNode first))
                return TryInsertCommand(document, commandIndex - 1, commandText, out text);

            text = document.Text;
            if (string.IsNullOrWhiteSpace(commandText)) return false;
            commandText = NormalizeLineEndings(commandText, document.NewLine);
            text = document.Text.Insert(first.Span.Start, commandText + document.NewLine);
            return true;
        }

        public static bool TryRemoveCommand(ScenarioTextDocument document, int commandIndex, out string text)
        {
            text = document?.Text;
            if (document == null || !document.TryGetCommandNode(commandIndex, out ScenarioTextDocumentNode node)) return false;
            text = Replace(document.Text, GetRemovalRange(document.Text, node.Span), string.Empty);
            return true;
        }

        public static bool TryReplaceCommand(ScenarioTextDocument document, int commandIndex, string replacement,
            out string text)
        {
            text = document?.Text;
            if (document == null || replacement == null ||
                !document.TryGetCommandNode(commandIndex, out ScenarioTextDocumentNode node)) return false;
            replacement = NormalizeLineEndings(replacement, document.NewLine);
            text = Replace(document.Text, node.Span, replacement);
            return true;
        }

        public static bool TryMoveCommand(ScenarioTextDocument document, int sourceCommandIndex, int destinationCommandIndex,
            out string text)
        {
            text = document?.Text;
            if (document == null || sourceCommandIndex == destinationCommandIndex ||
                !document.TryGetCommandNode(sourceCommandIndex, out ScenarioTextDocumentNode source) ||
                !document.TryGetCommandNode(destinationCommandIndex, out ScenarioTextDocumentNode destination)) return false;

            ScenarioTextSpan sourceRange = GetRemovalRange(document.Text, source.Span);
            string moving = document.Text.Substring(source.Span.Start, source.Span.Length);
            string withoutSource = Replace(document.Text, sourceRange, string.Empty);
            int destinationStart = destination.Span.Start;
            int destinationEnd = destination.Span.End;
            if (sourceRange.End <= destinationStart)
            {
                destinationStart -= sourceRange.Length;
                destinationEnd -= sourceRange.Length;
            }

            bool movingDown = sourceCommandIndex < destinationCommandIndex;
            int insertionIndex = movingDown ? destinationEnd : destinationStart;
            string insertion = movingDown
                ? document.NewLine + moving
                : moving + document.NewLine;

            insertionIndex = Math.Max(0, Math.Min(insertionIndex, withoutSource.Length));
            text = withoutSource.Insert(insertionIndex, insertion);
            return true;
        }

        private static ScenarioTextSpan GetRemovalRange(string text, ScenarioTextSpan span)
        {
            int end = span.End;
            if (end < text.Length && text[end] == '\r') end++;
            if (end < text.Length && text[end] == '\n') end++;
            if (end > span.End) return new ScenarioTextSpan(span.Start, end, span.StartLine, span.EndLine);

            int start = span.Start;
            if (start > 0 && text[start - 1] == '\n')
            {
                start--;
                if (start > 0 && text[start - 1] == '\r') start--;
            }
            else if (start > 0 && text[start - 1] == '\r')
            {
                start--;
            }

            return new ScenarioTextSpan(start, end, span.StartLine, span.EndLine);
        }

        private static string Replace(string text, ScenarioTextSpan span, string replacement)
        {
            if (span.Start < 0 || span.End < span.Start || span.End > text.Length) return text;
            return text.Substring(0, span.Start) + replacement + text.Substring(span.End);
        }

        private static bool EndsWithLineBreak(string text)
        {
            return text.EndsWith("\n", StringComparison.Ordinal) || text.EndsWith("\r", StringComparison.Ordinal);
        }

        private static string NormalizeLineEndings(string text, string newLine)
        {
            return text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", newLine);
        }
    }
}