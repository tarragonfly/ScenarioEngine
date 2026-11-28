using System;
using System.Collections.Generic;

namespace ScenarioEngine
{
    public enum ScenarioTextDocumentNodeKind
    {
        Command,
        Trivia,
        Unknown,
        Error,
    }

    [Serializable]
    public readonly struct ScenarioTextSpan
    {
        public readonly int Start;
        public readonly int End;
        public readonly int StartLine;
        public readonly int EndLine;

        public ScenarioTextSpan(int start, int end, int startLine, int endLine)
        {
            Start = start;
            End = end;
            StartLine = startLine;
            EndLine = endLine;
        }

        public int Length => End - Start;
    }

    /// <summary>
    /// A source-preserving node. <see cref="RawText"/> always comes directly from
    /// the .scn source; unknown and invalid content is deliberately retained.
    /// </summary>
    public sealed class ScenarioTextDocumentNode
    {
        public ScenarioTextDocumentNodeKind Kind;
        public ScenarioTextSpan Span;
        public string RawText;
        public CommandBase Command;
        public int CommandIndex = -1;

        public bool IsCommand => Kind == ScenarioTextDocumentNodeKind.Command && Command != null;
    }

    /// <summary>
    /// Lossless in-memory view of a .scn file for editor tooling. It does not
    /// replace the text file as the source of truth and is rebuilt after each edit.
    /// </summary>
    public sealed class ScenarioTextDocument
    {
        public string Text { get; }
        public string NewLine { get; }
        public IReadOnlyList<ScenarioTextDocumentNode> Nodes => _nodes;
        public IReadOnlyList<CommandBase> Commands => _commands;
        public IReadOnlyList<ScenarioDiagnostic> Diagnostics => _diagnostics;

        private readonly List<ScenarioTextDocumentNode> _nodes;
        private readonly List<CommandBase> _commands;
        private readonly List<ScenarioDiagnostic> _diagnostics;

        internal ScenarioTextDocument(string text, string newLine, List<ScenarioTextDocumentNode> nodes,
            List<CommandBase> commands, List<ScenarioDiagnostic> diagnostics)
        {
            Text = text ?? string.Empty;
            NewLine = newLine;
            _nodes = nodes;
            _commands = commands;
            _diagnostics = diagnostics;
        }

        public bool TryGetCommandNode(int commandIndex, out ScenarioTextDocumentNode node)
        {
            for (int nodeIndex = 0; nodeIndex < _nodes.Count; nodeIndex++)
            {
                ScenarioTextDocumentNode candidate = _nodes[nodeIndex];
                if (candidate.CommandIndex != commandIndex) continue;
                node = candidate;
                return true;
            }

            node = null;
            return false;
        }

        public void AddDiagnostic(ScenarioDiagnostic diagnostic)
        {
            _diagnostics.Add(diagnostic);
        }
    }
}