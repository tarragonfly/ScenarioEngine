using System;
using System.Collections.Generic;
using System.Globalization;

namespace ScenarioEngine
{
    /// <summary>A syntax problem in an expression. <see cref="Start"/> is the 0-based offset in the parsed text.</summary>
    public sealed class ScenarioExpressionError
    {
        public string Message;
        public int Start;
        public int Length;
    }

    /// <summary>One variable an expression read while it was evaluated, kept for the Playback Log.</summary>
    [Serializable]
    public sealed class ScenarioVariableRead
    {
        public string Key;
        public string Value;
        public bool IsMissing;
    }

    /// <summary>
    /// What an expression can read while it is evaluated. <see cref="PendingValues"/> holds writes made earlier in
    /// the same assignment list; <see cref="Random"/> is null where random() is not allowed (conditions).
    /// </summary>
    public sealed class ScenarioExpressionInputs
    {
        public ScenarioBlackboard Blackboard;
        public IReadOnlyDictionary<string, object> PendingValues;
        /// <summary>Preset or inferred type of a variable, used for the value of one that has not been set yet.</summary>
        public Func<string, VariableType?> GetDeclaredType;
        public ScenarioRandom Random;
        /// <summary>When not null, every variable read is added here.</summary>
        public List<ScenarioVariableRead> Reads;
    }

    /// <summary>
    /// A parsed scenario expression such as <c>Gold - Price * 2</c> or <c>Karma &gt; 3 || HasBadge</c>, used by
    /// <c>@set</c>/<c>set:</c> values and <c>if:</c> conditions. Values are Bool, Int, Float or String; Int with
    /// Float gives Float, and nothing else converts implicitly, so mistakes surface at validation. A variable
    /// with no value reads as its declared type's default; one whose type nobody knows takes the default of the
    /// value it is combined with (0, false or empty), matching how conditions treat missing variables.
    /// </summary>
    public sealed class ScenarioExpression
    {
        private readonly ExpressionNode _root;
        private readonly List<string> _variableKeys;

        /// <summary>The expression text exactly as written, without surrounding whitespace.</summary>
        public string Source { get; }

        /// <summary>Variables the expression reads, in first-use order without repeats.</summary>
        public IReadOnlyList<string> VariableKeys => _variableKeys;

        public bool UsesRandom { get; }

        public static IReadOnlyList<string> FunctionNames => ExpressionParser.FunctionNames;

        private ScenarioExpression(string source, ExpressionNode root, List<string> variableKeys, bool usesRandom)
        {
            Source = source;
            _root = root;
            _variableKeys = variableKeys;
            UsesRandom = usesRandom;
        }

        /// <summary>Parses a whole expression, such as the text of an if: argument.</summary>
        public static bool TryParse(string text, out ScenarioExpression expression, out ScenarioExpressionError error)
        {
            string source = text ?? string.Empty;
            if (!TryParsePrefix(source, 0, out expression, out int end, out error)) return false;
            if (end >= source.Length) return true;
            expression = null;
            error = new ScenarioExpressionError
            {
                Message = "';' separates assignments and cannot appear in a condition.",
                Start = end,
                Length = 1,
            };
            return false;
        }

        /// <summary>
        /// Parses an expression that starts at <paramref name="start"/> and ends at the first ';' outside quotes or
        /// at the end of <paramref name="text"/>; <paramref name="end"/> is that position. Used for assignment values.
        /// </summary>
        public static bool TryParsePrefix(string text, int start, out ScenarioExpression expression, out int end,
            out ScenarioExpressionError error)
        {
            expression = null;
            ExpressionParser parser = new ExpressionParser(text ?? string.Empty, start);
            if (!parser.TryTokenize(out error))
            {
                end = parser.End;
                return false;
            }

            end = parser.End;
            if (!parser.TryParse(out ExpressionNode root, out error)) return false;
            string source = parser.Text.Substring(start, end - start).Trim();
            expression = new ScenarioExpression(source, root, parser.VariableKeys, parser.UsesRandom);
            return true;
        }

        /// <summary>True when the whole expression is one literal; <paramref name="text"/> is its invariant value (strings unquoted).</summary>
        public bool IsLiteral(out VariableValueKind kind, out string text)
        {
            kind = VariableValueKind.String;
            text = null;
            if (_root is not ExpressionLiteralNode literal) return false;
            switch (literal.Value.Kind)
            {
                case ExpressionValueKind.Bool:
                    kind = VariableValueKind.Bool;
                    text = literal.Value.Bool ? "true" : "false";
                    return true;
                case ExpressionValueKind.Int:
                    kind = VariableValueKind.Int;
                    text = literal.Value.Int.ToString(CultureInfo.InvariantCulture);
                    return true;
                case ExpressionValueKind.Float:
                    kind = VariableValueKind.Float;
                    text = literal.SourceText;
                    return true;
                case ExpressionValueKind.String:
                    kind = VariableValueKind.String;
                    text = literal.Value.String;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>True when the whole expression is one variable name.</summary>
        public bool IsVariable(out string key)
        {
            key = (_root as ExpressionVariableNode)?.Key;
            return key != null;
        }

        /// <summary>Evaluates the expression. The result is a boxed bool, int, float or string, or null when it only read unknown, unset variables.</summary>
        public bool TryEvaluate(ScenarioExpressionInputs inputs, out object result, out string error)
        {
            result = null;
            if (!_root.TryEvaluate(inputs, out ExpressionValue value, out error)) return false;
            result = value.ToObject();
            return true;
        }

        /// <summary>
        /// Works out the result type without running the expression. <paramref name="getVariableType"/> returns null
        /// for a variable whose type nobody knows; such a variable takes the type of what it is combined with.
        /// <paramref name="type"/> is null when the result depends only on unknown variables.
        /// </summary>
        public bool TryGetResultType(Func<string, VariableType?> getVariableType, out VariableType? type, out string error)
            => _root.TryGetType(getVariableType, out type, out error);

        public override string ToString() => Source;
    }
}