using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomPropertyDrawer(typeof(ReadOnlyAttribute))]
    internal sealed class ReadOnlyDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            PropertyField field = new PropertyField(property, preferredLabel);
            field.SetEnabled(false);
            return field;
        }
    }
}