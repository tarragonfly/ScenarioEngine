using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomPropertyDrawer(typeof(LabelAttribute))]
    [CustomPropertyDrawer(typeof(HideLabelAttribute))]
    internal sealed class LabelDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            string text = attribute is LabelAttribute label ? label.Text : string.Empty;
            return new PropertyField(property, text);
        }
    }
}