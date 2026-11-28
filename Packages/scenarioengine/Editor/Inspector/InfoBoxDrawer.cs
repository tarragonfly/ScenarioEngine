using ScenarioEngine.Inspector;

using UnityEditor;

using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    [CustomPropertyDrawer(typeof(InfoBoxAttribute))]
    internal sealed class InfoBoxDrawer : DecoratorDrawer
    {
        public override VisualElement CreatePropertyGUI()
        {
            return new HelpBox(((InfoBoxAttribute)attribute).Message, HelpBoxMessageType.Info);
        }
    }
}