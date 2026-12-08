using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomPropertyDrawer(typeof(DropdownAttribute))]
    internal sealed class DropdownDrawer : PropertyDrawer
    {
        private const float PickButtonWidth = 20f;

        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            DropdownAttribute dropdown = (DropdownAttribute)attribute;
            if (property.propertyType != SerializedPropertyType.String)
                return new HelpBox($"[Dropdown] needs a string field, and {property.displayName} is not one.", HelpBoxMessageType.Error);

            SerializedObject serializedObject = property.serializedObject;
            string ownerPath = FieldOwner.PathOf(property);
            Func<IEnumerable<DropdownChoice>> readChoices = () =>
                FieldOwner.TryReadMemberOfNearestOwner(serializedObject, ownerPath, dropdown.ChoicesMember, out object choices)
                    ? choices as IEnumerable<DropdownChoice>
                    : null;

            return dropdown.AllowTyping
                ? CreateTextFieldWithPickButton(property, readChoices)
                : CreatePickOnlyField(property, readChoices);
        }

        private VisualElement CreatePickOnlyField(SerializedProperty property, Func<IEnumerable<DropdownChoice>> readChoices)
        {
            DropdownChoiceField field = new DropdownChoiceField(preferredLabel, readChoices);
            field.AddToClassList(BaseField<string>.alignedFieldUssClassName);
            field.BindProperty(property);
            return field;
        }

        private VisualElement CreateTextFieldWithPickButton(SerializedProperty property,
            Func<IEnumerable<DropdownChoice>> readChoices)
        {
            VisualElement row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;

            TextField textField = new TextField(preferredLabel);
            textField.AddToClassList(BaseField<string>.alignedFieldUssClassName);
            textField.style.flexGrow = 1f;
            textField.style.flexShrink = 1f;
            textField.BindProperty(property);
            row.Add(textField);

            Button pickButton = new Button { tooltip = "Pick from the list." };
            pickButton.style.width = PickButtonWidth;
            pickButton.style.flexShrink = 0f;
            VisualElement arrow = new VisualElement { pickingMode = PickingMode.Ignore };
            arrow.AddToClassList(BasePopupField<string, string>.arrowUssClassName);
            pickButton.Add(arrow);
            pickButton.clicked += () => DropdownChoiceMenu.Show(pickButton.worldBound, readChoices(), textField.value,
                picked => textField.value = picked);
            row.Add(pickButton);
            return row;
        }
    }
}