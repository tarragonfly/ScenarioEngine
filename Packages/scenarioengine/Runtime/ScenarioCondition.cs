using System;
using System.Collections.Generic;
using ScenarioEngine.Inspector;
using UnityEngine;

namespace ScenarioEngine
{
public enum ConditionOperator
{
    IsTrue,
    IsFalse,
    Equals,
    NotEquals,
    GreaterThan,
    LessThan,
}

public enum LogicMode
{
    /// <summary>All conditions must pass (AND).</summary>
    All,
    /// <summary>At least one condition must pass (OR).</summary>
    Any,
}

/// <summary>A single variable check against the <see cref="ScenarioBlackboard"/>.</summary>
[Serializable]
public class ScenarioCondition
{
#if UNITY_EDITOR
    private static Func<IEnumerable<DropdownChoice>> s_blackboardKeyChoices;

    public static void RegisterBlackboardKeyDropdown(Func<IEnumerable<DropdownChoice>> provider) => s_blackboardKeyChoices = provider;
#endif

    [HideLabel]
    [Tooltip("The blackboard variable key to read.")]
#if UNITY_EDITOR
    [Dropdown(nameof(GetBlackboardKeys), AllowTyping = true)]
#endif
    public string VariableKey;

    [Row("OpRow", Width = 0.55f), HideLabel]
    [Tooltip("Comparison operator to apply.")]
    public ConditionOperator Operator = ConditionOperator.IsTrue;

    [Row("OpRow"), HideLabel]
    [Tooltip("Value to compare against. Not used for IsTrue / IsFalse operators.")]
    [ShowIf(nameof(NeedsCompareValue))]
    public string CompareValue;

    public bool NeedsCompareValue => Operator != ConditionOperator.IsTrue && Operator != ConditionOperator.IsFalse;

#if UNITY_EDITOR
    private IEnumerable<DropdownChoice> GetBlackboardKeys()
        => s_blackboardKeyChoices?.Invoke();
#endif

    /// <summary>
    /// Evaluates this condition against the supplied <paramref name="blackboard"/>.
    /// A missing key is treated as false / zero / empty string.
    /// IsTrue/IsFalse use truthy semantics: non-zero numbers and non-empty strings
    /// are considered true, not just bool values.
    /// </summary>
    public bool Evaluate(ScenarioBlackboard blackboard)
    {
        return EvaluateDetailed(blackboard).Result;
    }

    /// <summary>
    /// Evaluates this condition and preserves the values and conversion state that
    /// led to the result for previews, diagnostics, and branch tracing.
    /// </summary>
    public ScenarioConditionEvaluation EvaluateDetailed(ScenarioBlackboard blackboard)
    {
        ScenarioConditionEvaluation evaluation = new ScenarioConditionEvaluation
        {
            VariableKey = VariableKey,
            Operator = Operator,
            CompareValue = CompareValue,
        };
        if (blackboard == null || string.IsNullOrEmpty(VariableKey))
        {
            evaluation.IsMissing = true;
            evaluation.Result = false;
            return evaluation;
        }

        bool hasValue = blackboard.Variables.TryGetValue(VariableKey, out object raw);
        evaluation.IsMissing = !hasValue;
        evaluation.ActualValue = raw?.ToString() ?? string.Empty;

        switch (Operator)
        {
            case ConditionOperator.IsTrue:
                evaluation.Result = IsTruthy(raw);
                break;

            case ConditionOperator.IsFalse:
                evaluation.Result = !IsTruthy(raw);
                break;

            case ConditionOperator.Equals:
                evaluation.Result = hasValue && EvaluateEquals(raw, negate: false);
                break;

            case ConditionOperator.NotEquals:
                evaluation.Result = !hasValue || EvaluateEquals(raw, negate: true);
                break;

            case ConditionOperator.GreaterThan:
                evaluation.Result = EvaluateNumeric(raw, gt: true, evaluation);
                break;

            case ConditionOperator.LessThan:
                evaluation.Result = EvaluateNumeric(raw, gt: false, evaluation);
                break;

            default:
                Debug.LogWarning($"[ScenarioCondition] Unhandled operator '{Operator}' for key '{VariableKey}'.");
                evaluation.Result = false;
                break;
        }

        return evaluation;
    }

    private bool EvaluateEquals(object raw, bool negate)
    {
        string asString = raw?.ToString() ?? string.Empty;
        bool equal = string.Equals(asString, CompareValue ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        return negate ? !equal : equal;
    }

    private bool EvaluateNumeric(object raw, bool gt, ScenarioConditionEvaluation evaluation)
    {
        if (!float.TryParse(CompareValue,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out float threshold))
        {
            evaluation.HasInvalidComparisonValue = true;
            return false;
        }

        float current = 0f;
        if (raw != null)
        {
            current = raw switch
            {
                float f => f,
                int   i => (float)i,
                bool  b => b ? 1f : 0f,
                _       => float.TryParse(raw?.ToString(), System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out float parsed) ? parsed : 0f,
            };
        }

        return gt ? current > threshold : current < threshold;
    }

    private static bool IsTruthy(object raw)
    {
        if (raw == null) return false;

        return raw switch
        {
            bool   b => b,
            int    i => i != 0,
            float  f => f != 0f,
            string s => !string.IsNullOrEmpty(s),
            _        => false,
        };
    }
}

[Serializable]
public sealed class ScenarioConditionEvaluation
{
    public string VariableKey;
    public ConditionOperator Operator;
    public string ActualValue;
    public string CompareValue;
    public bool IsMissing;
    public bool HasInvalidComparisonValue;
    public bool Result;
}

[Serializable]
public sealed class ScenarioConditionGroupEvaluation
{
    public LogicMode Mode;
    public bool Result;
    public int ShortCircuitIndex = -1;
    public readonly List<ScenarioConditionEvaluation> Conditions = new List<ScenarioConditionEvaluation>();
    /// <summary>The if: expression that was evaluated; null for a condition list.</summary>
    public string Expression;
    /// <summary>Variables the expression read, with the values it saw.</summary>
    public readonly List<ScenarioVariableRead> Reads = new List<ScenarioVariableRead>();
    /// <summary>Why the expression could not be evaluated (division by zero, wrong types); null when it was.</summary>
    public string Error;
}

/// <summary>
/// A compound condition that evaluates a list of <see cref="ScenarioCondition"/> entries
/// using either <see cref="LogicMode.All"/> (AND) or <see cref="LogicMode.Any"/> (OR) logic,
/// or one <see cref="Expression"/> (text: if:"Gold >= Price &amp;&amp; !HasMap") in place of the list.
/// </summary>
[Serializable]
public class ConditionGroup
{
    [Tooltip("Optional expression such as Gold >= 10 && !HasMap. When set, it replaces the condition list.")]
    public string Expression;

    [Row("Header", Width = 0.35f, LabelWidth = 45)]
    [Tooltip("All: every condition must pass. Any: at least one must pass.")]
    [HideIf(nameof(UsesExpression))]
    public LogicMode Mode = LogicMode.All;

    [HideIf(nameof(UsesExpression))]
    public List<ScenarioCondition> Conditions = new List<ScenarioCondition>();

    // Parsed once per source text; an Inspector edit changes Expression and so reparses.
    [NonSerialized] private ScenarioExpression _expression;
    [NonSerialized] private string _expressionSource;

    public bool UsesExpression => !string.IsNullOrWhiteSpace(Expression);

    /// <summary>True when there is something to test: an expression or at least one condition.</summary>
    public bool HasCondition => UsesExpression || Conditions != null && Conditions.Count > 0;

    /// <summary>The parsed <see cref="Expression"/>, cached until the text changes. False with a message when it does not parse.</summary>
    public bool TryGetExpression(out ScenarioExpression expression, out string error)
    {
        error = null;
        if (_expression != null && string.Equals(_expressionSource, Expression, StringComparison.Ordinal))
        {
            expression = _expression;
            return true;
        }

        if (!ScenarioExpression.TryParse(Expression, out expression, out ScenarioExpressionError parseError))
        {
            error = $"'{Expression}' is not a valid condition: {parseError.Message}";
            return false;
        }

        _expression = expression;
        _expressionSource = Expression;
        return true;
    }

    /// <summary>Evaluates the group. An empty condition list returns false so that unconfigured branches take the false path.</summary>
    public bool Evaluate(ScenarioBlackboard blackboard)
    {
        return EvaluateDetailed(blackboard).Result;
    }

    public ScenarioConditionGroupEvaluation EvaluateDetailed(ScenarioBlackboard blackboard) => EvaluateDetailed(blackboard, null);

    /// <param name="getDeclaredType">Preset or inferred type, so an expression reads an unset variable as that type's default.</param>
    public ScenarioConditionGroupEvaluation EvaluateDetailed(ScenarioBlackboard blackboard, Func<string, VariableType?> getDeclaredType)
    {
        if (UsesExpression) return EvaluateExpression(blackboard, getDeclaredType);
        ScenarioConditionGroupEvaluation evaluation = new ScenarioConditionGroupEvaluation {Mode = Mode};
        if (Conditions == null || Conditions.Count == 0)
        {
            evaluation.Result = false;
            return evaluation;
        }

        // All stops at the first false condition, Any at the first true one; the rest are never evaluated.
        bool stopResult = Mode == LogicMode.Any;
        for (int conditionIndex = 0; conditionIndex < Conditions.Count; conditionIndex++)
        {
            ScenarioCondition condition = Conditions[conditionIndex];
            ScenarioConditionEvaluation conditionEvaluation = condition?.EvaluateDetailed(blackboard) ??
                new ScenarioConditionEvaluation {IsMissing = true, Result = false};
            evaluation.Conditions.Add(conditionEvaluation);
            if (conditionEvaluation.Result != stopResult) continue;
            evaluation.ShortCircuitIndex = conditionIndex;
            evaluation.Result = stopResult;
            return evaluation;
        }

        evaluation.Result = !stopResult;
        return evaluation;
    }

    /// <summary>
    /// Conditions get no random generator, so random() fails here: a condition is evaluated again when a save is
    /// restored, and a fresh roll there could take a different path. Rolls belong in @set.
    /// </summary>
    private ScenarioConditionGroupEvaluation EvaluateExpression(ScenarioBlackboard blackboard, Func<string, VariableType?> getDeclaredType)
    {
        ScenarioConditionGroupEvaluation evaluation = new ScenarioConditionGroupEvaluation {Mode = Mode, Expression = Expression};
        if (!TryGetExpression(out ScenarioExpression expression, out string error))
        {
            evaluation.Error = error;
            return evaluation;
        }

        ScenarioExpressionInputs inputs = new ScenarioExpressionInputs
        {
            Blackboard = blackboard,
            GetDeclaredType = getDeclaredType,
            Reads = evaluation.Reads,
        };
        if (!expression.TryEvaluate(inputs, out object result, out error))
        {
            evaluation.Error = error;
            return evaluation;
        }

        // An expression that only read unknown, unset variables counts as false, like a missing variable in IsTrue.
        if (result == null || result is bool)
        {
            evaluation.Result = result is true;
            return evaluation;
        }

        evaluation.Error = $"A condition must be true or false, but '{Expression}' gave {result}.";
        return evaluation;
    }
}
}