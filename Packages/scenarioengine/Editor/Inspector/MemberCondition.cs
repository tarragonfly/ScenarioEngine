using System;
using System.Globalization;

using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    internal static class MemberCondition
    {
        private const long NonSerializedStatePollMilliseconds = 250;

        public static bool TryEvaluate(SerializedObject serializedObject, string ownerPath,
            MemberConditionAttribute condition, out bool met, out string problem)
        {
            met = false;
            if (!FieldOwner.TryReadMember(serializedObject, ownerPath, condition.Member, out object value, out problem))
                return false;

            if (condition.ComparesValue)
            {
                if (TryCompare(value, condition.Value, out met)) return true;
                problem = $"'{condition.Member}' is {DescribeType(value)}, so it can't be compared with the {DescribeType(condition.Value)} value '{condition.Value}'.";
                return false;
            }

            if (value is bool flag)
            {
                met = flag;
                return true;
            }

            problem = $"'{condition.Member}' is not a bool, so the attribute needs a value to compare it with.";
            return false;
        }

        private static bool TryCompare(object memberValue, object expectedValue, out bool areEqual)
        {
            areEqual = Equals(memberValue, expectedValue);
            if (areEqual || memberValue == null || expectedValue == null) return true;
            if (memberValue.GetType() == expectedValue.GetType()) return true;
            if (!IsNumberOrEnum(memberValue) || !IsNumberOrEnum(expectedValue)) return false;

            CultureInfo invariant = CultureInfo.InvariantCulture;
            areEqual = IsFloatOrDouble(memberValue) || IsFloatOrDouble(expectedValue)
                ? Mathf.Approximately(Convert.ToSingle(memberValue, invariant), Convert.ToSingle(expectedValue, invariant))
                : Convert.ToDecimal(memberValue, invariant) == Convert.ToDecimal(expectedValue, invariant);
            return true;
        }

        private static bool IsNumberOrEnum(object value)
        {
            TypeCode typeCode = Type.GetTypeCode(value.GetType());
            return typeCode >= TypeCode.SByte && typeCode <= TypeCode.Decimal;
        }

        private static bool IsFloatOrDouble(object value)
        {
            return value is float || value is double;
        }

        private static string DescribeType(object value)
        {
            return value == null ? "null" : value.GetType().Name;
        }

        public static void KeepEvaluating(VisualElement element, SerializedObject serializedObject, Action evaluate)
        {
            evaluate();
            element.RegisterCallback<AttachToPanelEvent>(_ => evaluate());
            element.TrackSerializedObjectValue(serializedObject, _ => evaluate());
            element.schedule.Execute(evaluate).Every(NonSerializedStatePollMilliseconds);
        }
    }
}