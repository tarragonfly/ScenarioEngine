using System;
using System.Collections.Generic;

using UnityEditor;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomPropertyDrawer(typeof(ScenarioCondition))]
    [CustomPropertyDrawer(typeof(ConditionGroup))]
    [CustomPropertyDrawer(typeof(ChoiceEntry))]
    [CustomPropertyDrawer(typeof(VariableAssignment))]
    [CustomPropertyDrawer(typeof(BlackboardPresetEntry))]
    public class FieldLayoutDrawer : PropertyDrawer
    {
        private const float IndentUnderLabel = 15f;

        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            VisualElement root = new VisualElement();
            VisualElement fields = root;
            bool isListItem = property.propertyPath.EndsWith("]", StringComparison.Ordinal);
            if (!isListItem && !string.IsNullOrEmpty(preferredLabel))
            {
                root.Add(new Label(preferredLabel));
                fields = new VisualElement();
                fields.style.marginLeft = IndentUnderLabel;
                root.Add(fields);
            }

            FieldLayout.AddFields(fields, property, DrawnType());
            return root;
        }

        private Type DrawnType()
        {
            Type type = fieldInfo.FieldType;
            if (type.IsArray) return type.GetElementType();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) return type.GetGenericArguments()[0];
            return type;
        }
    }
}