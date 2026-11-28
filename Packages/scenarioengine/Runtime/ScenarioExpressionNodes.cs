using System;
using System.Collections.Generic;
using static ScenarioEngine.ExpressionTypeRules;

namespace ScenarioEngine
{
    /// <summary>One piece of a parsed expression tree. Each node evaluates itself and works out its result type.</summary>
    internal abstract class ExpressionNode
    {
        public int Start;
        public int Length;
        public abstract bool TryEvaluate(ScenarioExpressionInputs inputs, out ExpressionValue value, out string error);
        public abstract bool TryGetType(Func<string, VariableType?> getVariableType, out VariableType? type, out string error);
    }

    internal sealed class ExpressionLiteralNode : ExpressionNode
    {
        public ExpressionValue Value;
        /// <summary>Number text as written, so Float literals keep their spelling.</summary>
        public string SourceText;

        public override bool TryEvaluate(ScenarioExpressionInputs inputs, out ExpressionValue value, out string error)
        {
            value = Value;
            error = null;
            return true;
        }

        public override bool TryGetType(Func<string, VariableType?> getVariableType, out VariableType? type, out string error)
        {
            error = null;
            type = Value.Kind switch
            {
                ExpressionValueKind.Bool => VariableType.Bool,
                ExpressionValueKind.Int => VariableType.Int,
                ExpressionValueKind.Float => VariableType.Float,
                _ => VariableType.String,
            };
            return true;
        }
    }

    internal sealed class ExpressionVariableNode : ExpressionNode
    {
        public string Key;

        public override bool TryEvaluate(ScenarioExpressionInputs inputs, out ExpressionValue value, out string error)
        {
            error = null;
            object raw = null;
            bool found = inputs?.PendingValues != null && inputs.PendingValues.TryGetValue(Key, out raw) ||
                         inputs?.Blackboard != null && inputs.Blackboard.Variables.TryGetValue(Key, out raw);
            if (found && ExpressionValue.TryFromObject(raw, out value))
            {
                inputs.Reads?.Add(new ScenarioVariableRead { Key = Key, Value = value.Describe() });
                return true;
            }

            VariableType? declared = inputs?.GetDeclaredType?.Invoke(Key);
            value = declared == null ? ExpressionValue.Missing : ExpressionValue.DefaultOf(declared.Value);
            inputs?.Reads?.Add(new ScenarioVariableRead { Key = Key, Value = value.Describe(), IsMissing = true });
            return true;
        }

        public override bool TryGetType(Func<string, VariableType?> getVariableType, out VariableType? type, out string error)
        {
            error = null;
            type = getVariableType?.Invoke(Key);
            return true;
        }
    }

    internal sealed class ExpressionUnaryNode : ExpressionNode
    {
        public char Operator;
        public ExpressionNode Operand;

        public override bool TryEvaluate(ScenarioExpressionInputs inputs, out ExpressionValue value, out string error)
        {
            value = default;
            if (!Operand.TryEvaluate(inputs, out ExpressionValue operand, out error)) return false;
            if (Operator == '!')
            {
                if (operand.Kind == ExpressionValueKind.Missing) operand = ExpressionValue.FromBool(false);
                if (operand.Kind != ExpressionValueKind.Bool)
                {
                    error = $"'!' needs true or false, not {TypeName(operand.Kind)} {operand.Describe()}.";
                    return false;
                }

                value = ExpressionValue.FromBool(!operand.Bool);
                return true;
            }

            if (operand.Kind == ExpressionValueKind.Missing) operand = ExpressionValue.FromInt(0);
            if (operand.Kind == ExpressionValueKind.Float)
            {
                value = ExpressionValue.FromFloat(-operand.Float);
                return true;
            }

            if (operand.Kind != ExpressionValueKind.Int)
            {
                error = $"'-' needs a number, not {TypeName(operand.Kind)} {operand.Describe()}.";
                return false;
            }

            if (operand.Int == int.MinValue)
            {
                error = $"-({operand.Int}) is outside the Int range.";
                return false;
            }

            value = ExpressionValue.FromInt(-operand.Int);
            return true;
        }

        public override bool TryGetType(Func<string, VariableType?> getVariableType, out VariableType? type, out string error)
        {
            if (!Operand.TryGetType(getVariableType, out VariableType? operand, out error))
            {
                type = null;
                return false;
            }

            if (Operator == '!')
            {
                type = VariableType.Bool;
                if (operand == null || operand == VariableType.Bool) return true;
                error = $"'!' needs true or false, not {TypeName(operand)}.";
                return false;
            }

            type = operand;
            if (IsNumberType(operand)) return true;
            error = $"'-' needs a number, not {TypeName(operand)}.";
            return false;
        }
    }

    internal sealed class ExpressionBinaryNode : ExpressionNode
    {
        public string Operator;
        public ExpressionNode Left;
        public ExpressionNode Right;

        public override bool TryEvaluate(ScenarioExpressionInputs inputs, out ExpressionValue value, out string error)
        {
            value = default;
            if (!Left.TryEvaluate(inputs, out ExpressionValue left, out error)) return false;
            if (Operator == "&&" || Operator == "||") return TryEvaluateLogic(inputs, left, out value, out error);
            if (!Right.TryEvaluate(inputs, out ExpressionValue right, out error)) return false;

            switch (Operator)
            {
                case "==":
                case "!=":
                    FillMissing(ref left, ref right, ExpressionValueKind.Int);
                    if (!TryEquals(left, right, out bool equal, out error)) return false;
                    value = ExpressionValue.FromBool(Operator == "==" ? equal : !equal);
                    return true;
                case "<":
                case "<=":
                case ">":
                case ">=":
                    FillMissing(ref left, ref right, ExpressionValueKind.Int);
                    if (!left.IsNumber || !right.IsNumber)
                    {
                        error = $"'{Operator}' compares numbers, not {TypeName(left.Kind)} {left.Describe()} and {TypeName(right.Kind)} {right.Describe()}.";
                        return false;
                    }

                    value = ExpressionValue.FromBool(Compare(left, right));
                    return true;
                default:
                    FillMissing(ref left, ref right, ExpressionValueKind.Int);
                    return TryCalculate(left, right, out value, out error);
            }
        }

        private bool TryEvaluateLogic(ScenarioExpressionInputs inputs, ExpressionValue left, out ExpressionValue value,
            out string error)
        {
            value = default;
            if (!TryReadBool(left, out bool leftValue, out error)) return false;
            bool isAnd = Operator == "&&";
            if (isAnd ? !leftValue : leftValue)
            {
                value = ExpressionValue.FromBool(leftValue);
                return true;
            }

            if (!Right.TryEvaluate(inputs, out ExpressionValue right, out error)) return false;
            if (!TryReadBool(right, out bool rightValue, out error)) return false;
            value = ExpressionValue.FromBool(rightValue);
            return true;
        }

        private bool TryReadBool(ExpressionValue operand, out bool result, out string error)
        {
            error = null;
            result = operand.Kind == ExpressionValueKind.Bool && operand.Bool;
            if (operand.Kind == ExpressionValueKind.Bool || operand.Kind == ExpressionValueKind.Missing) return true;
            error = $"'{Operator}' needs true or false on both sides, not {TypeName(operand.Kind)} {operand.Describe()}.";
            return false;
        }

        private bool TryEquals(ExpressionValue left, ExpressionValue right, out bool equal, out string error)
        {
            error = null;
            equal = false;
            if (left.Kind == ExpressionValueKind.Int && right.Kind == ExpressionValueKind.Int) equal = left.Int == right.Int;
            // Scenario == compares exact values, like C#. A tolerance here would let == disagree with < and >.
#pragma warning disable TF2003
            else if (left.IsNumber && right.IsNumber) equal = left.AsFloat == right.AsFloat;
#pragma warning restore TF2003
            else if (left.Kind == ExpressionValueKind.Bool && right.Kind == ExpressionValueKind.Bool) equal = left.Bool == right.Bool;
            else if (left.Kind == ExpressionValueKind.String && right.Kind == ExpressionValueKind.String)
                equal = string.Equals(left.String, right.String, StringComparison.OrdinalIgnoreCase);
            else
            {
                error = $"'{Operator}' cannot compare {TypeName(left.Kind)} {left.Describe()} with {TypeName(right.Kind)} {right.Describe()}.";
                return false;
            }

            return true;
        }

        private bool Compare(ExpressionValue left, ExpressionValue right)
        {
            if (left.Kind == ExpressionValueKind.Int && right.Kind == ExpressionValueKind.Int)
            {
                switch (Operator)
                {
                    case "<": return left.Int < right.Int;
                    case "<=": return left.Int <= right.Int;
                    case ">": return left.Int > right.Int;
                    default: return left.Int >= right.Int;
                }
            }

            float leftFloat = left.AsFloat;
            float rightFloat = right.AsFloat;
            switch (Operator)
            {
                case "<": return leftFloat < rightFloat;
                case "<=": return leftFloat <= rightFloat;
                case ">": return leftFloat > rightFloat;
                default: return leftFloat >= rightFloat;
            }
        }

        private bool TryCalculate(ExpressionValue left, ExpressionValue right, out ExpressionValue value, out string error)
        {
            value = default;
            error = null;
            if (Operator == "+" && left.Kind == ExpressionValueKind.String && right.Kind == ExpressionValueKind.String)
            {
                value = ExpressionValue.FromString(left.String + right.String);
                return true;
            }

            if (!left.IsNumber || !right.IsNumber)
            {
                error = Operator == "+"
                    ? $"'+' adds two numbers or joins two texts, not {TypeName(left.Kind)} {left.Describe()} and {TypeName(right.Kind)} {right.Describe()}."
                    : $"'{Operator}' needs numbers, not {TypeName(left.Kind)} {left.Describe()} and {TypeName(right.Kind)} {right.Describe()}.";
                return false;
            }

            if ((Operator == "/" || Operator == "%") && (right.Kind == ExpressionValueKind.Int ? right.Int == 0 : right.Float == 0f))
            {
                error = $"{left.Describe()} {Operator} {right.Describe()} divides by zero.";
                return false;
            }

            if (left.Kind == ExpressionValueKind.Int && right.Kind == ExpressionValueKind.Int)
                return TryCalculateInts(left, right, out value, out error);
            return TryCalculateFloats(left, right, out value, out error);
        }

        private bool TryCalculateInts(ExpressionValue left, ExpressionValue right, out ExpressionValue value, out string error)
        {
            value = default;
            error = null;
            try
            {
                int result = Operator switch
                {
                    "+" => checked(left.Int + right.Int),
                    "-" => checked(left.Int - right.Int),
                    "*" => checked(left.Int * right.Int),
                    "/" => checked(left.Int / right.Int),
                    _ => checked(left.Int % right.Int),
                };
                value = ExpressionValue.FromInt(result);
                return true;
            }
            catch (OverflowException)
            {
                error = $"{left.Describe()} {Operator} {right.Describe()} is outside the Int range.";
                return false;
            }
        }

        private bool TryCalculateFloats(ExpressionValue left, ExpressionValue right, out ExpressionValue value, out string error)
        {
            value = default;
            error = null;
            float leftFloat = left.AsFloat;
            float rightFloat = right.AsFloat;
            float floatResult = Operator switch
            {
                "+" => leftFloat + rightFloat,
                "-" => leftFloat - rightFloat,
                "*" => leftFloat * rightFloat,
                "/" => leftFloat / rightFloat,
                _ => leftFloat % rightFloat,
            };
            // Infinity would be written to the blackboard, saved as text and rejected when the save loads.
            if (float.IsNaN(floatResult) || float.IsInfinity(floatResult))
            {
                error = $"{left.Describe()} {Operator} {right.Describe()} is too large for a number.";
                return false;
            }

            value = ExpressionValue.FromFloat(floatResult);
            return true;
        }

        public override bool TryGetType(Func<string, VariableType?> getVariableType, out VariableType? type, out string error)
        {
            type = null;
            if (!Left.TryGetType(getVariableType, out VariableType? left, out error)) return false;
            if (!Right.TryGetType(getVariableType, out VariableType? right, out error)) return false;
            switch (Operator)
            {
                case "&&":
                case "||":
                    type = VariableType.Bool;
                    if ((left == null || left == VariableType.Bool) && (right == null || right == VariableType.Bool)) return true;
                    error = $"'{Operator}' needs true or false on both sides, not {TypeName(left)} and {TypeName(right)}.";
                    return false;
                case "==":
                case "!=":
                    type = VariableType.Bool;
                    if (left == null || right == null || left == right || IsNumberType(left) && IsNumberType(right)) return true;
                    error = $"'{Operator}' cannot compare {TypeName(left)} with {TypeName(right)}.";
                    return false;
                case "<":
                case "<=":
                case ">":
                case ">=":
                    type = VariableType.Bool;
                    if (IsNumberType(left) && IsNumberType(right)) return true;
                    error = $"'{Operator}' compares numbers, not {TypeName(left)} and {TypeName(right)}.";
                    return false;
                default:
                    return TryGetCalculationType(left, right, out type, out error);
            }
        }

        /// <summary>Result type of +, -, *, / or %: String + String joins texts, numbers calculate.</summary>
        private bool TryGetCalculationType(VariableType? left, VariableType? right, out VariableType? type, out string error)
        {
            error = null;
            VariableType? leftType = left ?? right;
            VariableType? rightType = right ?? left;
            if (Operator == "+" && leftType == VariableType.String && rightType == VariableType.String)
            {
                type = VariableType.String;
                return true;
            }

            if (IsNumberType(leftType) && IsNumberType(rightType))
            {
                type = CombineNumberTypes(leftType, rightType);
                return true;
            }

            type = null;
            error = Operator == "+"
                ? $"'+' adds two numbers or joins two texts, not {TypeName(left)} and {TypeName(right)}."
                : $"'{Operator}' needs numbers, not {TypeName(left)} and {TypeName(right)}.";
            return false;
        }
    }

    internal sealed class ExpressionCallNode : ExpressionNode
    {
        /// <summary>Lower-case function name.</summary>
        public string Name;
        public List<ExpressionNode> Arguments;

        public override bool TryEvaluate(ScenarioExpressionInputs inputs, out ExpressionValue value, out string error)
        {
            value = default;
            if (!TryEvaluateNumberArguments(inputs, out ExpressionValue[] arguments, out bool allInts, out error)) return false;
            switch (Name)
            {
                case "abs":
                    return TryEvaluateAbs(arguments[0], allInts, out value, out error);
                case "min":
                case "max":
                    error = null;
                    value = EvaluateMinOrMax(arguments, allInts);
                    return true;
                case "clamp":
                    return TryEvaluateClamp(arguments, allInts, out value, out error);
                default:
                    return TryEvaluateRandom(inputs, arguments, allInts, out value, out error);
            }
        }

        /// <summary>Evaluates every argument; a Missing argument reads as Int 0, anything but a number fails.</summary>
        private bool TryEvaluateNumberArguments(ScenarioExpressionInputs inputs, out ExpressionValue[] arguments,
            out bool allInts, out string error)
        {
            arguments = new ExpressionValue[Arguments.Count];
            allInts = true;
            for (int index = 0; index < Arguments.Count; index++)
            {
                if (!Arguments[index].TryEvaluate(inputs, out arguments[index], out error)) return false;
                if (arguments[index].Kind == ExpressionValueKind.Missing) arguments[index] = ExpressionValue.FromInt(0);
                if (!arguments[index].IsNumber)
                {
                    error = $"{Name}() needs numbers, not {TypeName(arguments[index].Kind)} {arguments[index].Describe()}.";
                    return false;
                }

                allInts &= arguments[index].Kind == ExpressionValueKind.Int;
            }

            error = null;
            return true;
        }

        private static bool TryEvaluateAbs(ExpressionValue argument, bool isInt, out ExpressionValue value, out string error)
        {
            value = default;
            error = null;
            if (!isInt)
            {
                value = ExpressionValue.FromFloat(Math.Abs(argument.Float));
                return true;
            }

            if (argument.Int == int.MinValue)
            {
                error = $"abs({argument.Int}) is outside the Int range.";
                return false;
            }

            value = ExpressionValue.FromInt(Math.Abs(argument.Int));
            return true;
        }

        private ExpressionValue EvaluateMinOrMax(ExpressionValue[] arguments, bool allInts)
        {
            bool takeLeft = Name == "min"
                ? arguments[0].AsFloat <= arguments[1].AsFloat
                : arguments[0].AsFloat >= arguments[1].AsFloat;
            if (allInts) takeLeft = Name == "min" ? arguments[0].Int <= arguments[1].Int : arguments[0].Int >= arguments[1].Int;
            ExpressionValue chosen = takeLeft ? arguments[0] : arguments[1];
            return allInts ? chosen : ExpressionValue.FromFloat(chosen.AsFloat);
        }

        private static bool TryEvaluateClamp(ExpressionValue[] arguments, bool allInts, out ExpressionValue value, out string error)
        {
            value = default;
            error = null;
            if (allInts ? arguments[1].Int > arguments[2].Int : arguments[1].AsFloat > arguments[2].AsFloat)
            {
                error = $"clamp() needs low <= high, but got {arguments[1].Describe()} and {arguments[2].Describe()}.";
                return false;
            }

            value = allInts
                ? ExpressionValue.FromInt(Math.Min(Math.Max(arguments[0].Int, arguments[1].Int), arguments[2].Int))
                : ExpressionValue.FromFloat(Math.Min(Math.Max(arguments[0].AsFloat, arguments[1].AsFloat), arguments[2].AsFloat));
            return true;
        }

        private static bool TryEvaluateRandom(ScenarioExpressionInputs inputs, ExpressionValue[] arguments, bool allInts,
            out ExpressionValue value, out string error)
        {
            value = default;
            error = null;
            if (inputs?.Random == null)
            {
                error = "random() can only be used in @set or set:. Store the roll in a variable, then test that variable.";
                return false;
            }

            if (allInts ? arguments[0].Int > arguments[1].Int : arguments[0].AsFloat > arguments[1].AsFloat)
            {
                error = $"random() needs min <= max, but got {arguments[0].Describe()} and {arguments[1].Describe()}.";
                return false;
            }

            value = allInts
                ? ExpressionValue.FromInt(inputs.Random.NextInt(arguments[0].Int, arguments[1].Int))
                : ExpressionValue.FromFloat(inputs.Random.NextFloat(arguments[0].AsFloat, arguments[1].AsFloat));
            return true;
        }

        public override bool TryGetType(Func<string, VariableType?> getVariableType, out VariableType? type, out string error)
        {
            type = null;
            error = null;
            VariableType? combined = null;
            bool allUnknown = true;
            foreach (ExpressionNode argument in Arguments)
            {
                if (!argument.TryGetType(getVariableType, out VariableType? argumentType, out error)) return false;
                if (!IsNumberType(argumentType))
                {
                    error = $"{Name}() needs numbers, not {TypeName(argumentType)}.";
                    return false;
                }

                if (argumentType == null) continue;
                combined = allUnknown ? argumentType : CombineNumberTypes(combined, argumentType);
                allUnknown = false;
            }

            // An unknown, unset argument reads as Int 0 at runtime, so random() of unknowns is still a whole number.
            type = allUnknown && Name == "random" ? VariableType.Int : combined;
            return true;
        }
    }
}