using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomPropertyDrawer(typeof(ErrorIfAttribute))]
    internal sealed class ErrorIfDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            ErrorIfAttribute condition = (ErrorIfAttribute)attribute;
            SerializedObject serializedObject = property.serializedObject;
            string ownerPath = FieldOwner.PathOf(property);

            VisualElement root = new VisualElement();
            HelpBox errorBox = new HelpBox(condition.Message, HelpBoxMessageType.Error);
            root.Add(errorBox);
            root.Add(new PropertyField(property, preferredLabel));

            MemberCondition.KeepEvaluating(root, serializedObject, () =>
            {
                MemberCondition.TryEvaluate(serializedObject, ownerPath, condition, out bool met, out string problem);
                errorBox.text = string.IsNullOrEmpty(problem) ? condition.Message : problem;
                errorBox.style.display = met || !string.IsNullOrEmpty(problem) ? DisplayStyle.Flex : DisplayStyle.None;
            });
            return root;
        }
    }
}