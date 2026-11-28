using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.UIElements;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomPropertyDrawer(typeof(ShowIfAttribute))]
    [CustomPropertyDrawer(typeof(HideIfAttribute))]
    internal sealed class VisibilityDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            MemberConditionAttribute condition = (MemberConditionAttribute)attribute;
            bool showsWhenMet = condition is ShowIfAttribute;
            SerializedObject serializedObject = property.serializedObject;
            string ownerPath = FieldOwner.PathOf(property);

            VisualElement root = new VisualElement();
            HelpBox problemBox = new HelpBox(string.Empty, HelpBoxMessageType.Error);
            root.Add(problemBox);
            root.Add(new PropertyField(property, preferredLabel));

            MemberCondition.KeepEvaluating(root, serializedObject, () =>
            {
                bool evaluated = MemberCondition.TryEvaluate(serializedObject, ownerPath, condition, out bool met, out string problem);
                problemBox.text = problem;
                problemBox.style.display = string.IsNullOrEmpty(problem) ? DisplayStyle.None : DisplayStyle.Flex;
                DisplayStyle display = !evaluated || met == showsWhenMet ? DisplayStyle.Flex : DisplayStyle.None;
                root.style.display = display;
                if (root.parent is PropertyField host) host.style.display = display;
            });
            return root;
        }
    }
}